using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;
using Shader = MoonWorks.Graphics.Shader;

namespace Xanadu.Rendering.Spine;

/// <summary>
/// GPU-driven Draw Preparation + DGC (<c>VK_EXT_device_generated_commands</c>) command stream emitter
/// (Docs/xslang/spine.md §1, §5).
/// Walks alive GPU World entities, resolves direct component + <c>MaterialRef</c> bindings,
/// buckets Opaque vs Ordered/Translucent draws, and splits Pass Epochs (<c>@0</c> vs <c>@1</c> for <c>ReadsBackdrop</c>).
/// </summary>
internal sealed class SpineDrawPrep : IDisposable
{
    public const uint MaxDraws = 16384;
    private const int MaxShaders = 32;

    // Matches DeviceLayer's DGC STRIDE = 32 bytes: { uint pipeline; uint vertexCount; uint instanceCount; uint firstVertex; uint firstInstance; uint pad0, pad1, pad2; }
    private const uint DrawCommandBytes = 32;

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct DrawPrepUniform
    {
        public ulong WorldMetaAddr;
        public ulong OpaqueCmdAddr;
        public ulong OrderedCmdAddr;
        public ulong OpaqueMeshCmdAddr;
        public ulong OrderedMeshCmdAddr;
        public ulong CountsAddr;
        public uint EntityCount;
        public uint TargetSurfaceId;
        public uint Epoch;
        public uint ShaderCount;
        public fixed uint ShaderCompBits[MaxShaders];
        public fixed uint ShaderFlags[MaxShaders]; // bit 0 = Opaque, bit 1 = ReadsBackdrop, bit 2 = IsMeshlet, bits 8..15 = meshIdx
    }

    private const string DrawPrepSlang = """
        struct SpineWorldMeta {
            uint aliveCount; uint freeHead; uint maxEntities; uint backdropSampledIdx;
            uint64_t compMasks[65536];
            uint targets[65536];
            uint reads[65536];
            uint materials[65536];
            uint surfaceSampled[256];
            uint surfaceStorage[256];
            uint drawOrder[65536];
            uint meshEntities[16384];
            uint themes[65536];
        };
        struct DrawCmd { uint pipeline; uint vertexCount; uint instanceCount; uint firstVertex; uint firstInstance; uint pad0; uint pad1; uint pad2; };
        struct PrepArgs {
            uint64_t worldMetaAddr;
            uint64_t opaqueCmdAddr;
            uint64_t orderedCmdAddr;
            uint64_t opaqueMeshCmdAddr;
            uint64_t orderedMeshCmdAddr;
            uint64_t countsAddr;
            uint entityCount;
            uint targetSurfaceId;
            uint epoch;
            uint shaderCount;
            uint4 shaderCompBits[8];
            uint4 shaderFlags[8];
        };
        [[vk::binding(0, 2)]] ConstantBuffer<PrepArgs> args;

        [shader("compute")] [numthreads(64, 1, 1)]
        void prep(uint3 tid : SV_DispatchThreadID)
        {
            uint e = tid.x;
            SpineWorldMeta* world = (SpineWorldMeta*)args.worldMetaAddr;
            uint count = min(world->aliveCount, args.entityCount);
            if (e >= count) return;
            if (world->targets[e] != args.targetSurfaceId) return;

            uint64_t mask = world->compMasks[e];
            uint mat = world->materials[e];
            uint64_t matMask = mat != 0xFFFFFFFFu ? world->compMasks[mat] : 0ull;
            uint thm = world->themes[e];
            uint64_t thmMask = thm != 0xFFFFFFFFu ? world->compMasks[thm] : 0ull;
            uint64_t combined = mask | matMask | thmMask;

            uint* counts = (uint*)args.countsAddr;
            DrawCmd* opaqueBuf = (DrawCmd*)args.opaqueCmdAddr;
            DrawCmd* orderedBuf = (DrawCmd*)args.orderedCmdAddr;
            DrawCmd* opaqueMeshBuf = (DrawCmd*)args.opaqueMeshCmdAddr;
            DrawCmd* orderedMeshBuf = (DrawCmd*)args.orderedMeshCmdAddr;

            for (uint s = 0u; s < args.shaderCount; s++)
            {
                uint bit = args.shaderCompBits[s >> 2][s & 3u];
                if ((combined & (1ull << bit)) == 0ull) continue;
                uint flags = args.shaderFlags[s >> 2][s & 3u];
                bool readsBackdrop = (flags & 2u) != 0u;
                if ((args.epoch == 0u && readsBackdrop) || (args.epoch != 0u && !readsBackdrop))
                    continue;

                bool isOpaque = (flags & 1u) != 0u;
                bool isMeshlet = (flags & 4u) != 0u;
                if (isMeshlet)
                {
                    uint mIdx = (flags >> 8u) & 31u;
                    uint slot;
                    if (isOpaque)
                        InterlockedAdd(opaqueMeshBuf[mIdx].vertexCount, 1u, slot);
                    else
                        InterlockedAdd(orderedMeshBuf[mIdx].vertexCount, 1u, slot);
                    if (slot < 512u)
                        world->meshEntities[mIdx * 512u + slot] = e;
                    continue;
                }

                uint idx;
                if (isOpaque)
                {
                    InterlockedAdd(counts[0], 1u, idx);
                    if (idx < 16384u)
                    {
                        DrawCmd cmd = { s, 6u, 1u, e * 6u, 0u, 0u, 0u, 0u };
                        opaqueBuf[idx] = cmd;
                    }
                }
                else
                {
                    InterlockedAdd(counts[1], 1u, idx);
                    if (idx < 16384u)
                    {
                        DrawCmd cmd = { s, 6u, 1u, e * 6u, 0u, world->drawOrder[e], 0u, 0u };
                        orderedBuf[idx] = cmd;
                    }
                }
            }
        }

        [shader("compute")] [numthreads(1, 1, 1)]
        void sortOrdered(uint3 tid : SV_DispatchThreadID)
        {
            uint* counts = (uint*)args.countsAddr;
            uint n = min(counts[1], 16384u);
            if (n <= 1u) return;
            DrawCmd* buf = (DrawCmd*)args.orderedCmdAddr;
            for (uint i = 1u; i < n; i++)
            {
                DrawCmd key = buf[i];
                uint j = i;
                while (j > 0u && buf[j - 1u].pad0 > key.pad0)
                {
                    buf[j] = buf[j - 1u];
                    j--;
                }
                buf[j] = key;
            }
        }
        """;

    private const string QuadVertexSlang = """
        struct SpineFrameData { float time; float dt; uint frameIndex; uint entityCount; float2 screenSize; uint round; uint backdropBindless; };
        [[vk::binding(0, 1)]] ConstantBuffer<SpineFrameData> _spineFrame;
        struct VertOut {
            float4 pos : SV_Position;
            [[vk::location(0)]] nointerpolation uint entityId : ENTITY_ID;
            [[vk::location(1)]] nointerpolation uint primId : PRIM_ID;
            [[vk::location(2)]] float2 uv : TEXCOORD0;
            [[vk::location(3)]] float2 local : TEXCOORD1;
            [[vk::location(4)]] float2 rectSize : TEXCOORD2;
            [[vk::location(5)]] float3 worldPos : TEXCOORD3;
            [[vk::location(6)]] float3 normal : TEXCOORD4;
        };
        [shader("vertex")]
        VertOut quadVert(uint vid : SV_VertexID, uint baseVert : SV_StartVertexLocation)
        {
            static const float2 corners[6] = {
                float2(0, 0), float2(1, 0), float2(1, 1),
                float2(0, 0), float2(1, 1), float2(0, 1)
            };
            float2 uv = corners[vid % 6u];
            float2 ndc = uv * 2.0 - 1.0;
            VertOut o;
            o.pos = float4(ndc.x, -ndc.y, 0.0, 1.0);
            o.entityId = (baseVert + vid) / 6u;
            o.primId = 0u;
            o.uv = uv;
            o.local = uv * _spineFrame.screenSize;
            o.rectSize = _spineFrame.screenSize;
            o.worldPos = float3(o.local, 0.0);
            o.normal = float3(0.0, 0.0, 1.0);
            return o;
        }
        """;

    private readonly GraphicsDevice _device;
    private readonly ComputePipeline _prepPipeline;
    private readonly ComputePipeline _sortPipeline;
    private readonly Shader _quadVertex;
    private readonly Buffer _opaqueCommands;
    private readonly Buffer _orderedCommands;
    private readonly Buffer _opaqueMeshCommands;
    private readonly Buffer _orderedMeshCommands;
    private readonly Buffer _countsBuffer;
    private readonly TransferBuffer _zeroCounts;
    private readonly TransferBuffer _initMeshCmds;

    public SpineDrawPrep(GraphicsDevice device)
    {
        _device = device;
        CompiledShader prepSpirv = SlangShaders.CompileWrapped(DrawPrepSlang, "prep", "compute", samplerSpace: 0, uniformSpace: 2);
        _prepPipeline = ComputePipeline.Create(device, prepSpirv.Spirv, "main", new ComputePipelineCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            NumUniformBuffers = 1,
            ThreadCountX = 64,
            ThreadCountY = 1,
            ThreadCountZ = 1,
        });

        CompiledShader sortSpirv = SlangShaders.CompileWrapped(DrawPrepSlang, "sortOrdered", "compute", samplerSpace: 0, uniformSpace: 2);
        _sortPipeline = ComputePipeline.Create(device, sortSpirv.Spirv, "main", new ComputePipelineCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            NumUniformBuffers = 1,
            ThreadCountX = 1,
            ThreadCountY = 1,
            ThreadCountZ = 1,
        });

        CompiledShader vertSpirv = SlangShaders.CompileWrapped(QuadVertexSlang, "quadVert", "vertex", samplerSpace: 0, uniformSpace: 1);
        _quadVertex = Shader.Create(device, vertSpirv.Spirv, "main", new ShaderCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            Stage = ShaderStage.Vertex,
            NumUniformBuffers = 4,
        });

        BufferUsageFlags flags = BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite | BufferUsageFlags.Indirect;
        _opaqueCommands = Buffer.Create<byte>(device, flags, MaxDraws * DrawCommandBytes);
        _orderedCommands = Buffer.Create<byte>(device, flags, MaxDraws * DrawCommandBytes);
        _opaqueMeshCommands = Buffer.Create<byte>(device, flags, (uint)MaxShaders * DrawCommandBytes);
        _orderedMeshCommands = Buffer.Create<byte>(device, flags, (uint)MaxShaders * DrawCommandBytes);
        _countsBuffer = Buffer.Create<uint>(device, flags, 4);

        _zeroCounts = TransferBuffer.Create<uint>(device, TransferBufferUsage.Upload, 4);
        _initMeshCmds = TransferBuffer.Create<uint>(device, TransferBufferUsage.Upload, (uint)(MaxShaders * 8));
        Span<uint> m = _initMeshCmds.Map<uint>(cycle: false);
        m.Clear();
        for (uint i = 0; i < MaxShaders; i++)
        {
            int o = (int)(i * 8);
            m[o] = i;      // pipeline index in mesh PipelineSet
            m[o + 1] = 0u; // groupCountX (incremented atomically by DrawPrep)
            m[o + 2] = 1u; // groupCountY
            m[o + 3] = 1u; // groupCountZ
        }
        _initMeshCmds.Unmap();
    }

    public Shader QuadVertex => _quadVertex;
    public ulong OpaqueCommandsAddr => DeviceLayer.Addresses ? DeviceLayer.Address(_opaqueCommands) : 0;
    public ulong OrderedCommandsAddr => DeviceLayer.Addresses ? DeviceLayer.Address(_orderedCommands) : 0;
    public ulong OpaqueMeshCommandsAddr => DeviceLayer.Addresses ? DeviceLayer.Address(_opaqueMeshCommands) : 0;
    public ulong OrderedMeshCommandsAddr => DeviceLayer.Addresses ? DeviceLayer.Address(_orderedMeshCommands) : 0;
    public ulong OpaqueCountAddr => DeviceLayer.Addresses ? DeviceLayer.Address(_countsBuffer) : 0;
    public ulong OrderedCountAddr => DeviceLayer.Addresses ? DeviceLayer.Address(_countsBuffer) + 4UL : 0;
    public ulong OpaqueMeshCountAddr => DeviceLayer.Addresses ? DeviceLayer.Address(_countsBuffer) + 8UL : 0;
    public ulong OrderedMeshCountAddr => DeviceLayer.Addresses ? DeviceLayer.Address(_countsBuffer) + 12UL : 0;

    public unsafe void Dispatch(
        CommandBuffer cmd,
        SpinePlan plan,
        ulong worldMetaAddr,
        uint entityCount,
        uint targetSurfaceId,
        uint epoch)
    {
        if (worldMetaAddr == 0 || plan.Shaders.Fragments.Count == 0)
            return;

        uint meshCount = (uint)Math.Min(plan.Shaders.Geometry.Count, MaxShaders);
        Span<uint> z = _zeroCounts.Map<uint>(cycle: true);
        z[0] = 0u;
        z[1] = 0u;
        z[2] = meshCount;
        z[3] = meshCount;
        _zeroCounts.Unmap();

        // Zero vertex draw counts and reset mesh indirect commands for this pass/epoch
        CopyPass copy = cmd.BeginCopyPass();
        copy.UploadToBuffer(
            new TransferBufferLocation { TransferBuffer = _zeroCounts.Handle, Offset = 0 },
            new BufferRegion { Buffer = _countsBuffer.Handle, Offset = 0, Size = 16 },
            cycle: false);
        if (meshCount > 0)
        {
            uint meshBytes = meshCount * DrawCommandBytes;
            copy.UploadToBuffer(
                new TransferBufferLocation { TransferBuffer = _initMeshCmds.Handle, Offset = 0 },
                new BufferRegion { Buffer = _opaqueMeshCommands.Handle, Offset = 0, Size = meshBytes },
                cycle: false);
            copy.UploadToBuffer(
                new TransferBufferLocation { TransferBuffer = _initMeshCmds.Handle, Offset = 0 },
                new BufferRegion { Buffer = _orderedMeshCommands.Handle, Offset = 0, Size = meshBytes },
                cycle: false);
        }
        cmd.EndCopyPass(copy);
        DeviceLayer.Barrier(cmd);

        var args = new DrawPrepUniform
        {
            WorldMetaAddr = worldMetaAddr,
            OpaqueCmdAddr = OpaqueCommandsAddr,
            OrderedCmdAddr = OrderedCommandsAddr,
            OpaqueMeshCmdAddr = OpaqueMeshCommandsAddr,
            OrderedMeshCmdAddr = OrderedMeshCommandsAddr,
            CountsAddr = OpaqueCountAddr,
            EntityCount = Math.Max(256u, entityCount),
            TargetSurfaceId = targetSurfaceId,
            Epoch = epoch,
            ShaderCount = (uint)Math.Min(plan.Shaders.Fragments.Count, MaxShaders),
        };

        var compByName = new Dictionary<string, uint>(StringComparer.Ordinal);
        foreach (SpineComponentSlot c in plan.Components)
            compByName[c.Name] = (uint)c.ComponentId;

        var meshByComp = new Dictionary<string, uint>(StringComparer.Ordinal);
        for (int g = 0; g < (int)meshCount; g++)
        {
            if (plan.Shaders.Geometry[g].EntityComponent is { } ec)
                meshByComp[ec] = (uint)g;
        }

        for (int i = 0; i < (int)args.ShaderCount; i++)
        {
            FragmentShaderEntry f = plan.Shaders.Fragments[i];
            args.ShaderCompBits[i] = f.PrimaryComponent is { } cname && compByName.TryGetValue(cname, out uint bit) ? bit : 63u;
            uint flags = (f.Opaque ? 1u : 0u) | (f.ReadsBackdrop ? 2u : 0u);
            if (f.PrimaryComponent is { } pc && meshByComp.TryGetValue(pc, out uint mIdx))
                flags |= 4u | (mIdx << 8);
            args.ShaderFlags[i] = flags;
        }

        ComputePass pass = cmd.BeginComputePass([], []);
        pass.BindComputePipeline(_prepPipeline);
        cmd.PushComputeUniformData(&args, (uint)sizeof(DrawPrepUniform), slot: 0);
        uint groups = (uint)Math.Max(1, ((int)args.EntityCount + 63) / 64);
        pass.Dispatch(groups, 1, 1);
        cmd.EndComputePass(pass);
        DeviceLayer.Barrier(cmd);

        ComputePass sortPass = cmd.BeginComputePass([], []);
        sortPass.BindComputePipeline(_sortPipeline);
        cmd.PushComputeUniformData(&args, (uint)sizeof(DrawPrepUniform), slot: 0);
        sortPass.Dispatch(1, 1, 1);
        cmd.EndComputePass(sortPass);
        DeviceLayer.Barrier(cmd);
    }

    public void Dispose()
    {
        _initMeshCmds.Dispose();
        _zeroCounts.Dispose();
        _countsBuffer.Dispose();
        _orderedMeshCommands.Dispose();
        _opaqueMeshCommands.Dispose();
        _orderedCommands.Dispose();
        _opaqueCommands.Dispose();
        _quadVertex.Dispose();
        _sortPipeline.Dispose();
        _prepPipeline.Dispose();
    }
}
