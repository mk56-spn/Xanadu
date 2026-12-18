using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using XSlang.Compiler;
using Buffer = MoonWorks.Graphics.Buffer;
using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// Owns a <see cref="SpinePlan"/>'s VRAM (Docs/xslang/spine.md §8): the world meta, presence bitsets, scalar block,
/// inbox counts, args table and 1-frame arena at their fixed BDA slots; a column per component sized by the plan's
/// entities and reflected stride; inbox, outbox and system-local list buffers; the plan's pool Buffers (<see cref="SpineBuffers"/>); pooled Surfaces (mips,
/// depth, History) with set-4 bindless handles; and the backdrop mip pyramid for Pass Epochs.
/// </summary>
internal sealed class SpinePools : ISpineState, IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly SpinePlan _plan;
    private readonly SpineRetire _retire;

    private readonly Buffer _worldMeta;
    private readonly Buffer _frameArena;
    private readonly Buffer _world;
    private readonly Buffer _commands;
    private readonly Buffer _scalars;
    private readonly Buffer _counts;
    private readonly uint[] _inboxCounts;
    private readonly Buffer _args;
    private readonly Buffer[] _inboxBuffers;
    private readonly Buffer[] _outboxBuffers;
    private readonly Buffer[] _listBuffers;
    private readonly Dictionary<string, int> _inboxIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SpineScalarSlot> _scalarIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture?[]> _surfacePools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture?[]> _surfaceDepthPools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _historyFlipped = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture> _namedTextures = new(StringComparer.Ordinal);
    private readonly List<Texture> _uploadedTextures = [];

    private readonly byte[] _bdaUniformBytes;
    private readonly SpineUploads _uploads;
    private readonly SpineSidePools _side;
    private readonly uint[] _surfaceSampled = new uint[SpinePlan.MaxSurfaces];
    private readonly uint[] _surfaceStorage = new uint[SpinePlan.MaxSurfaces];
    private bool _surfaceTablesDirty = true;

    private Texture? _finalFrame;
    private Texture? _finalDepth;
    private Texture? _backdropMipTexture;
    private uint _backdropWidth, _backdropHeight;
    private int _finalFrameSamples = 1;

    public SpinePools(GraphicsDevice device, SpinePlan plan, SpineRetire retire)
    {
        (_device, _plan, _retire) = (device, plan, retire);
        _uploads = new SpineUploads(device, retire);
        _side = new SpineSidePools(device, plan, _uploads);

        _worldMeta = CreateStorageBuffer((uint)plan.WorldMetaBytes);
        _frameArena = CreateStorageBuffer((uint)(16 + Math.Max(4096, plan.FrameArenaBytes)));
        _world = CreateStorageBuffer(checked((uint)plan.World.Bytes));
        _commands = CreateStorageBuffer(checked((uint)plan.World.CommandBytes));
        _scalars = CreateStorageBuffer((uint)Math.Max(16, plan.ScalarBytes));
        _inboxCounts = new uint[Math.Max(4, plan.Inboxes.Count)];
        _counts = CreateStorageBuffer((uint)(_inboxCounts.Length * 4));
        _args = CreateStorageBuffer((uint)(plan.ArgsCount * SpinePlan.ArgsStride), indirect: true);

        _inboxBuffers = new Buffer[plan.Inboxes.Count];
        for (int i = 0; i < plan.Inboxes.Count; i++)
        {
            _inboxIndex[plan.Inboxes[i].Name] = i;
            _inboxBuffers[i] = CreateStorageBuffer((uint)Math.Max(64, plan.Inboxes[i].Stride * 64), gpuFilled: false);
        }

        _outboxBuffers = new Buffer[plan.Outboxes.Count];
        for (int i = 0; i < plan.Outboxes.Count; i++)
            _outboxBuffers[i] = CreateStorageBuffer((uint)Math.Max(16L, (long)plan.Outboxes[i].Capacity * plan.Outboxes[i].Stride));

        _listBuffers = new Buffer[plan.Lists.Count];
        for (int i = 0; i < plan.Lists.Count; i++)
            _listBuffers[i] = CreateStorageBuffer((uint)Math.Max(16L, (long)plan.Lists[i].Capacity * plan.Lists[i].Stride));

        foreach (SpineScalarSlot s in plan.Scalars)
            _scalarIndex[s.Name] = s;

        foreach (SpineSurfacePool sp in plan.SurfacePools)
        {
            int slots = sp.History ? sp.Count * 2 : sp.Count;
            _surfacePools[sp.Name] = new Texture?[slots];
            if (sp.DepthStencil)
                _surfaceDepthPools[sp.Name] = new Texture?[slots];
            if (sp.History)
                _historyFlipped[sp.Name] = false;
        }

        Buffers = new SpineBuffers(device, plan.Buffers, _uploads);

        _bdaUniformBytes = new byte[ListReach.BlockBytes(plan.BdaSlotCount)];
    }

    public IReadOnlyList<Buffer> OutboxBuffers => _outboxBuffers;

    /// <summary>The plan's <c>pool Buffer</c>s.</summary>
    public SpineBuffers Buffers { get; }

    public Buffer WorldMeta => _worldMeta;
    public Buffer World => _world;
    public Buffer FrameArena => _frameArena;
    /// <summary>The carry pass's table, the first frame of a keeping load (<see cref="SpineCarry"/>).</summary>
    public Buffer? CarryTable { get; set; }
    public Buffer ListBuffer(int list) => _listBuffers[list];
    public ulong ListAddress(int list) => DeviceLayer.Address(_listBuffers[list]);
    public Buffer? BufferOf(string name) => Buffers.Of(name);
    public ulong BufferAddress(string name) => Buffers.Of(name) is { } buffer ? DeviceLayer.Address(buffer) : 0UL;
    public Buffer? RelationRows(string name) => _side.Relations.Rows(name);
    public ReadOnlySpan<byte> BdaUniformBytes => _bdaUniformBytes;
    public Buffer Args => _args;
    public Texture? FinalFrame => _finalFrame;
    public int FinalFrameSamples => _finalFrameSamples;

    public void ResetFrameArena(CommandBuffer cmd)
    {
        ulong dataBase = DeviceLayer.Addresses ? DeviceLayer.Address(_frameArena) + 16UL : 0UL;
        Span<uint> header = stackalloc uint[4];
        header[0] = 0u;
        header[1] = (uint)_plan.FrameArenaBytes;
        header[2] = (uint)(dataBase & 0xFFFFFFFFUL);
        header[3] = (uint)(dataBase >> 32);
        _uploads.Add(_frameArena, 0, MemoryMarshal.AsBytes(header));
    }

    public void FlipHistorySlots()
    {
        foreach (string key in _historyFlipped.Keys)
            _historyFlipped[key] = !_historyFlipped[key];
    }

    /// <summary>Stages every inbox, scalar and texture the bridge wrote since the last frame, and every inbox's count (0 if unwritten).</summary>
    public void Stage(IGpuBridgeBackend bridge, IReadOnlyList<StagedInbox> inboxes, IReadOnlyList<StagedScalar> scalars, IReadOnlyList<StagedTexture> textures)
    {
        foreach (StagedScalar s in scalars)
        {
            if (!_scalarIndex.TryGetValue(s.Name, out SpineScalarSlot? slot))
                continue;
            int bytes = Math.Min(slot.Size, s.Bytes.Length);
            _uploads.Add(_scalars, (uint)slot.Offset, s.Bytes.Span[..bytes]);
        }

        Array.Clear(_inboxCounts);
        foreach (StagedInbox ib in inboxes)
        {
            if (!_inboxIndex.TryGetValue(ib.Name, out int idx))
                continue;
            SpineInboxSlot slot = _plan.Inboxes[idx];
            if (ib.Count > 0 && ib.Stride != slot.Stride)
                throw new InvalidOperationException($"Spine inbox {ib.Name}: the CPU's rows are {ib.Stride} bytes, the GPU's {slot.Stride}");
            if (_inboxBuffers[idx].Size < (uint)ib.Bytes.Length)
            {
                _retire.Defer(_inboxBuffers[idx]);
                _inboxBuffers[idx] = CreateStorageBuffer((uint)Math.Max(ib.Bytes.Length, (int)_inboxBuffers[idx].Size * 2), gpuFilled: false);
            }

            if (ib.Bytes.Length > 0)
                _uploads.Add(_inboxBuffers[idx], 0, ib.Bytes.Span);
            _inboxCounts[slot.CountIndex] = (uint)ib.Count;
        }
        // An inbox carries one frame's rows: one the CPU didn't write this frame is empty, not last frame's rows again.
        _uploads.Add(_counts, 0, MemoryMarshal.AsBytes(_inboxCounts.AsSpan()));
        _side.Events.Stage(_uploads);

        UploadTextures(bridge, textures);
    }

    /// <summary>Maps every staged upload in and readies uploaded textures for bindless sampling; the writes' chunk list (<see cref="SpineUploads.Flush"/>).</summary>
    public (ulong List, uint Chunks) Flush(CommandBuffer cmd)
    {
        (ulong, uint) writes = _uploads.Flush(cmd);
        foreach (Texture tex in _uploadedTextures)
            DeviceLayer.BindlessReady(cmd, tex, storage: false);
        _uploadedTextures.Clear();
        return writes;
    }

    public void BindFinalFrame(Texture swapchainTarget, int samples)
    {
        _finalFrame = swapchainTarget;
        _finalFrameSamples = samples == 4 ? 4 : 1;
        EnsurePoolTextures(swapchainTarget.Width, swapchainTarget.Height);

        // The final frame's own depth, cleared each frame even over another renderer's frame: what the opaque pre-pass
        // and the ordered draws test against, so a fill drawn early is never painted over by what lies under it.
        SampleCount count = _finalFrameSamples == 4 ? SampleCount.Four : SampleCount.One;
        if (_finalDepth is { } had && had.Width == swapchainTarget.Width && had.Height == swapchainTarget.Height && had.SampleCount == count)
            return;
        _retire.Defer(_finalDepth);
        _finalDepth = Texture.Create2D(_device, "spine:FinalFrame.depth", swapchainTarget.Width, swapchainTarget.Height,
            TextureFormat.D32FloatS8Uint, TextureUsageFlags.DepthStencilTarget, sampleCount: count);
    }

    /// <summary>Every buffer's device address into the global BDA table, at the plan's slots.</summary>
    public void RefreshBdaAddresses(SpineDrawPrep drawPrep)
    {
        if (!DeviceLayer.Addresses)
            return;

        byte[] table = _bdaUniformBytes;
        void Set(int slot, Buffer buffer, ulong offset = 0)
        {
            Span<ulong> dst = MemoryMarshal.Cast<byte, ulong>(table.AsSpan());
            if (slot < dst.Length)
                dst[slot] = DeviceLayer.Address(buffer) + offset;
        }

        Set(SpinePlan.WorldMetaSlot, _worldMeta);
        Set(SpinePlan.FrameArenaSlot, _frameArena);
        Set(SpinePlan.WorldSlot, _world);
        Set(SpinePlan.CommandsSlot, _commands);
        Set(SpinePlan.ScalarsSlot, _scalars);
        Set(SpinePlan.CountsSlot, _counts);
        Set(SpinePlan.ArgsSlot, _args);
        Set(SpinePlan.OpaqueCommandsSlot, drawPrep.QuadCommands);
        Set(SpinePlan.OrderedCommandsSlot, drawPrep.QuadCommands, SpineDrawPrep.OrderedQuadsOffset);
        Set(SpinePlan.OpaqueMeshCommandsSlot, drawPrep.MeshCommands);
        Set(SpinePlan.OrderedMeshCommandsSlot, drawPrep.MeshCommands, SpineDrawPrep.OrderedMeshesOffset(_plan));
        Set(SpinePlan.DrawCountsSlot, drawPrep.Counts);
        for (int i = 0; i < _plan.Inboxes.Count; i++)
            Set(_plan.Inboxes[i].BdaSlot, _inboxBuffers[i]);
        for (int i = 0; i < _plan.Outboxes.Count; i++)
            Set(_plan.Outboxes[i].BdaSlot, _outboxBuffers[i]);
        for (int i = 0; i < _plan.Lists.Count; i++)
            Set(_plan.Lists[i].BdaSlot, _listBuffers[i]);
        _side.Addresses((slot, buffer) => Set(slot, buffer));
        Buffers.Addresses((slot, buffer) => Set(slot, buffer));
        if (CarryTable is { } carry) Set(SpinePlan.CarrySlot, carry);
    }

    public void StageSurfaceTables()
    {
        if (!_surfaceTablesDirty)
            return;
        _surfaceTablesDirty = false;
        _uploads.Add(_worldMeta, (uint)_plan.SurfaceTablesOffset, MemoryMarshal.AsBytes(_surfaceSampled.AsSpan()));
        _uploads.Add(_worldMeta, (uint)(_plan.SurfaceTablesOffset + 4 * SpinePlan.MaxSurfaces), MemoryMarshal.AsBytes(_surfaceStorage.AsSpan()));
    }

    /// <summary>The world's meta block (cursor, targets, …) on the device.</summary>
    public ulong WorldMetaAddress => DeviceLayer.Address(_worldMeta);

    /// <summary>The world's archetype storage on the device (<see cref="SpineWorldLayout"/>).</summary>
    public ulong WorldAddress => DeviceLayer.Address(_world);

    public IReadOnlyList<SurfacePassPlan> BuildActiveSurfacePasses(bool over)
    {
        if (_finalFrame is null)
            return [];

        bool hasBackdropReader = false;
        foreach (FragmentShaderEntry frag in _plan.Shaders.Fragments)
            hasBackdropReader |= frag.ReadsBackdrop;

        uint backdropIdx = 0u;
        if (hasBackdropReader)
        {
            EnsureBackdropMipTexture(_finalFrame.Width, _finalFrame.Height);
            backdropIdx = _backdropMipTexture is not null ? DeviceLayer.BindlessSampled(_backdropMipTexture) : 0u;
        }

        return SpineSurfaceGraph.Build(_plan, _surfacePools, _surfaceDepthPools, _finalFrame, _finalDepth, _backdropMipTexture, backdropIdx, over);
    }

    private void EnsurePoolTextures(uint screenW, uint screenH)
    {
        uint nextSurfId = 1u;
        foreach (SpineSurfacePool sp in _plan.SurfacePools)
        {
            Texture?[] arr = _surfacePools[sp.Name];
            uint w = sp.ScreenSized ? Math.Max(1u, screenW) : (uint)Math.Max(1, sp.Width);
            uint h = sp.ScreenSized ? Math.Max(1u, screenH) : (uint)Math.Max(1, sp.Height);
            TextureFormat fmt = ParseFormat(sp.Format);
            uint mips = (uint)Math.Max(1, sp.Mips);
            int count = Math.Max(1, sp.Count);

            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] is not { } existing || existing.Width != w || existing.Height != h)
                {
                    _retire.Defer(arr[i]);
                    arr[i] = Texture.Create2D(_device, $"spine:{sp.Name}[{i}]", w, h, fmt,
                        TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler | TextureUsageFlags.ComputeStorageRead | TextureUsageFlags.ComputeStorageWrite,
                        levelCount: mips);
                }
                uint surfId = nextSurfId + (uint)i;
                if (i < count && surfId < SpinePlan.MaxSurfaces)
                {
                    uint sampledIdx = DeviceLayer.BindlessSampled(arr[i]!);
                    uint storageIdx = DeviceLayer.BindlessStorage(arr[i]!);
                    if (_surfaceSampled[surfId] != sampledIdx || _surfaceStorage[surfId] != storageIdx)
                    {
                        (_surfaceSampled[surfId], _surfaceStorage[surfId]) = (sampledIdx, storageIdx);
                        _surfaceTablesDirty = true;
                    }
                }
            }

            if (sp.DepthStencil && _surfaceDepthPools.TryGetValue(sp.Name, out Texture?[]? depthArr))
            {
                for (int i = 0; i < depthArr.Length; i++)
                {
                    if (depthArr[i] is { } existing && existing.Width == w && existing.Height == h)
                        continue;
                    _retire.Defer(depthArr[i]);
                    depthArr[i] = Texture.Create2D(_device, $"spine:{sp.Name}[{i}].depth", w, h, TextureFormat.D32FloatS8Uint,
                        TextureUsageFlags.DepthStencilTarget | TextureUsageFlags.Sampler);
                }
            }
            nextSurfId += (uint)count;
        }
    }

    /// <summary>The backdrop pyramid: the target's size, each side at least <see cref="SpineBackdropCodegen.Least"/>, every level.</summary>
    private void EnsureBackdropMipTexture(uint w, uint h)
    {
        w = Math.Max(w, (uint)SpineBackdropCodegen.Least);
        h = Math.Max(h, (uint)SpineBackdropCodegen.Least);
        if (_backdropMipTexture is not null && _backdropWidth == w && _backdropHeight == h)
            return;
        _retire.Defer(_backdropMipTexture);
        (_backdropWidth, _backdropHeight) = (w, h);
        _backdropMipTexture = Texture.Create2D(_device, "spine:backdrop_mips", w, h, TextureFormat.R16G16B16A16Float,
            TextureUsageFlags.Sampler | TextureUsageFlags.ComputeStorageRead | TextureUsageFlags.ComputeStorageWrite,
            levelCount: SpineBackdropCodegen.Levels);
    }

    private void UploadTextures(IGpuBridgeBackend bridge, IReadOnlyList<StagedTexture> textures)
    {
        foreach (StagedTexture st in textures)
        {
            if (st.Pixels.Length == 0) continue;
            uint neededLayers = (uint)Math.Max(st.LayerCount, st.Layer + 1);
            bool isArray = neededLayers > 1u;
            if (!_namedTextures.TryGetValue(st.Name, out Texture? tex)
                || tex.Width != (uint)st.Width
                || tex.Height != (uint)st.Height
                || tex.LayerCountOrDepth < neededLayers
                || (isArray && tex.Type != TextureType.TwoDimensionalArray))
            {
                _retire.Defer(tex);
                tex = isArray
                    ? Texture.Create2DArray(_device, $"spine:tex:{st.Name}", (uint)st.Width, (uint)st.Height, neededLayers,
                        TextureFormat.R8G8B8A8Unorm, TextureUsageFlags.Sampler)
                    : Texture.Create2D(_device, $"spine:tex:{st.Name}", (uint)st.Width, (uint)st.Height,
                        TextureFormat.R8G8B8A8Unorm, TextureUsageFlags.Sampler);
                _namedTextures[st.Name] = tex;
            }
            bridge.PublishTextureIndex(st.Name, isArray ? DeviceLayer.BindlessSampledArray(tex) : DeviceLayer.BindlessSampled(tex));

            _uploads.AddTexture(tex, (uint)st.Layer, (uint)st.Width, (uint)st.Height, st.Pixels.Span);
            _uploadedTextures.Add(tex);
        }
    }

    private static TextureFormat ParseFormat(string fmt) => fmt.Trim().ToLowerInvariant() switch
    {
        "rgba8" or "rgba8unorm" => TextureFormat.R8G8B8A8Unorm,
        "rgba32f" => TextureFormat.R32G32B32A32Float,
        "rg16f" => TextureFormat.R16G16Float,
        "r32f" => TextureFormat.R32Float,
        _ => TextureFormat.R16G16B16A16Float,
    };

    /// <summary>A storage buffer; one the GPU fills itself is touched (<see cref="SpineUploads.Touch"/>), an inbox the CPU fills each frame isn't.</summary>
    private Buffer CreateStorageBuffer(uint bytes, bool indirect = false, bool gpuFilled = true)
    {
        Buffer made = Buffer.Create<byte>(_device, BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite
            | BufferUsageFlags.GraphicsStorageRead | (indirect ? BufferUsageFlags.Indirect : 0), bytes);
        if (gpuFilled)
            _uploads.Touch(made);
        return made;
    }

    public void Dispose()
    {
        _uploads.Dispose(); _backdropMipTexture?.Dispose(); _finalDepth?.Dispose(); Buffers.Dispose();
        _worldMeta.Dispose(); _frameArena.Dispose(); _world.Dispose(); _commands.Dispose();
        _scalars.Dispose(); _counts.Dispose(); _args.Dispose(); _side.Dispose();
        foreach (Buffer b in _inboxBuffers) b.Dispose();
        foreach (Buffer b in _outboxBuffers) b.Dispose();
        foreach (Buffer b in _listBuffers) b.Dispose();
        foreach (Texture?[] arr in _surfacePools.Values) foreach (Texture? t in arr) t?.Dispose();
        foreach (Texture?[] arr in _surfaceDepthPools.Values) foreach (Texture? t in arr) t?.Dispose();
        foreach (Texture t in _namedTextures.Values) t.Dispose();
    }
}
