using System;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;
using Shader = MoonWorks.Graphics.Shader;

using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// GPU-driven draw preparation (Docs/xslang/spine.md §1, §5): owns the DGC command streams and runs the plan's
/// generated prep and sort passes (<see cref="SpineRuntimeShaders"/>), which walk live entities aiming at a pass's
/// target, bucket opaque and ordered draws, split Pass Epochs and put the ordered stream in draw order.
/// </summary>
internal sealed class SpineDrawPrep : IDisposable
{
    // Matches DeviceLayer's DGC STRIDE = 32 bytes (SpineDrawCmd).
    private const uint DrawCommandBytes = 32;

    private readonly ComputePipeline _prepArgsPipeline;
    private readonly ComputePipeline _prepPipeline;
    private readonly ComputePipeline _sortPipeline;
    private readonly TransferBuffer _resetCounts;
    private readonly TransferBuffer _resetMeshCmds;
    private readonly uint _meshCount;
    private readonly uint _prepArgsOffset;

    public SpineDrawPrep(GraphicsDevice device, SpinePlan plan)
    {
        _prepArgsPipeline = Compute(device, plan.Runtime.PrepArgs, 1, "spine:prep-args");
        _prepPipeline = Compute(device, plan.Runtime.Prep, 64, "spine:prep");
        _prepArgsOffset = (uint)(plan.PrepArgsIndex * SpinePlan.ArgsStride);
        _sortPipeline = Compute(device, plan.Runtime.Sort, SpinePlan.SortThreads, "spine:sort");
        QuadVertex = Shader.Create(device, plan.Runtime.QuadVertex.Spirv, "main", new ShaderCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            Stage = ShaderStage.Vertex,
            NumUniformBuffers = 4,
        });

        BufferUsageFlags flags = BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite | BufferUsageFlags.Indirect;
        OpaqueCommands = Buffer.Create<byte>(device, flags, SpinePlan.MaxDraws * DrawCommandBytes);
        OrderedCommands = Buffer.Create<byte>(device, flags, SpinePlan.MaxDraws * DrawCommandBytes);
        OpaqueMeshCommands = Buffer.Create<byte>(device, flags, SpinePlan.MaxShaders * DrawCommandBytes);
        OrderedMeshCommands = Buffer.Create<byte>(device, flags, SpinePlan.MaxShaders * DrawCommandBytes);
        Counts = Buffer.Create<uint>(device, flags, 4);

        _meshCount = (uint)Math.Min(plan.Shaders.Geometry.Count, SpinePlan.MaxShaders);
        _resetCounts = TransferBuffer.Create<uint>(device, TransferBufferUsage.Upload, 4);
        Span<uint> z = _resetCounts.Map<uint>(cycle: false);
        z[0] = 0u;
        z[1] = 0u;
        z[2] = _meshCount;
        z[3] = _meshCount;
        _resetCounts.Unmap();

        _resetMeshCmds = TransferBuffer.Create<uint>(device, TransferBufferUsage.Upload, SpinePlan.MaxShaders * 8);
        Span<uint> m = _resetMeshCmds.Map<uint>(cycle: false);
        m.Clear();
        for (uint i = 0; i < SpinePlan.MaxShaders; i++)
        {
            int o = (int)(i * 8);
            m[o] = i;      // pipeline index in the mesh PipelineSet
            m[o + 1] = 0u; // groupCountX, counted up by prep
            m[o + 2] = 1u;
            m[o + 3] = 1u;
        }
        _resetMeshCmds.Unmap();
    }

    public Shader QuadVertex { get; }
    public Buffer OpaqueCommands { get; }
    public Buffer OrderedCommands { get; }
    public Buffer OpaqueMeshCommands { get; }
    public Buffer OrderedMeshCommands { get; }
    public Buffer Counts { get; }

    public ulong OpaqueCountAddr => DeviceLayer.Address(Counts);
    public ulong OrderedCountAddr => DeviceLayer.Address(Counts) + 4UL;
    public ulong OpaqueMeshCountAddr => DeviceLayer.Address(Counts) + 8UL;
    public ulong OrderedMeshCountAddr => DeviceLayer.Address(Counts) + 12UL;

    /// <summary>
    /// Empties the streams, then prep over its query's rows (the GPU writes how many into <paramref name="args"/>) and the
    /// ordered sort, for the target and epoch in <paramref name="frame"/>.
    /// </summary>
    public unsafe void Dispatch<TFrame>(CommandBuffer cmd, in TFrame frame, ReadOnlySpan<byte> bda, Buffer args) where TFrame : unmanaged
    {
        CopyPass copy = cmd.BeginCopyPass();
        copy.UploadToBuffer(
            new TransferBufferLocation { TransferBuffer = _resetCounts.Handle, Offset = 0 },
            new BufferRegion { Buffer = Counts.Handle, Offset = 0, Size = 16 },
            cycle: false);
        if (_meshCount > 0)
        {
            uint bytes = _meshCount * DrawCommandBytes;
            copy.UploadToBuffer(
                new TransferBufferLocation { TransferBuffer = _resetMeshCmds.Handle, Offset = 0 },
                new BufferRegion { Buffer = OpaqueMeshCommands.Handle, Offset = 0, Size = bytes },
                cycle: false);
            copy.UploadToBuffer(
                new TransferBufferLocation { TransferBuffer = _resetMeshCmds.Handle, Offset = 0 },
                new BufferRegion { Buffer = OrderedMeshCommands.Handle, Offset = 0, Size = bytes },
                cycle: false);
        }
        cmd.EndCopyPass(copy);
        DeviceLayer.Barrier(cmd);

        Run(cmd, _prepArgsPipeline, frame, bda, 1u);
        Run(cmd, _prepPipeline, frame, bda, 0u, args, _prepArgsOffset);
        Run(cmd, _sortPipeline, frame, bda, 2u);
    }

    private static unsafe void Run<TFrame>(CommandBuffer cmd, ComputePipeline pipeline, in TFrame frame, ReadOnlySpan<byte> bda, uint groups,
        Buffer? args = null, uint argsOffset = 0) where TFrame : unmanaged
    {
        ComputePass pass = cmd.BeginComputePass([], []);
        pass.BindComputePipeline(pipeline);
        cmd.PushComputeUniformData(frame, slot: 0);
        fixed (byte* p = bda)
            cmd.PushComputeUniformData(p, (uint)bda.Length, ListReach.Slot);
        if (args is not null)
            pass.DispatchIndirect(args, argsOffset);
        else
            pass.Dispatch(groups, 1, 1);
        cmd.EndComputePass(pass);
        DeviceLayer.Barrier(cmd);
    }

    private static ComputePipeline Compute(GraphicsDevice device, CompiledShader shader, int threads, string name)
    {
        DeviceLayer.Naming(name);
        return ComputePipeline.Create(device, shader.Spirv, "main", new ComputePipelineCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            NumUniformBuffers = 4,
            ThreadCountX = (uint)threads,
            ThreadCountY = 1,
            ThreadCountZ = 1,
        });
    }

    public void Dispose()
    {
        _resetMeshCmds.Dispose();
        _resetCounts.Dispose();
        Counts.Dispose();
        OrderedMeshCommands.Dispose();
        OpaqueMeshCommands.Dispose();
        OrderedCommands.Dispose();
        OpaqueCommands.Dispose();
        QuadVertex.Dispose();
        _sortPipeline.Dispose();
        _prepPipeline.Dispose();
        _prepArgsPipeline.Dispose();
    }
}
