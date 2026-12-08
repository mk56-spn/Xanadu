using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using XSlang.Compiler;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Rendering.Spine;

/// <summary>
/// Owns a <see cref="SpinePlan"/>'s VRAM (Docs/xslang/spine.md §8): the world meta, presence bitsets, scalar block,
/// inbox counts, args table and 1-frame arena at their fixed BDA slots; a column per component sized by the plan's
/// entities and reflected stride; inbox, outbox and system-local list buffers; pooled Buffers and Surfaces (mips,
/// depth, History) with set-4 bindless handles; and the backdrop mip pyramid for Pass Epochs.
/// </summary>
internal sealed class SpinePools : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly SpinePlan _plan;

    private readonly Buffer _worldMeta;
    private readonly Buffer _frameArena;
    private readonly Buffer _presence;
    private readonly Buffer _scalars;
    private readonly Buffer _counts;
    private readonly Buffer _args;
    private readonly Buffer[] _componentBuffers;
    private readonly Buffer[] _inboxBuffers;
    private readonly Buffer[] _outboxBuffers;
    private readonly Buffer[] _listBuffers;
    private readonly Dictionary<string, int> _inboxIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SpineScalarSlot> _scalarIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture?[]> _surfacePools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture?[]> _surfaceDepthPools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Buffer[]> _bufferPools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _historyFlipped = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture> _namedTextures = new(StringComparer.Ordinal);
    private readonly List<Texture> _uploadedTextures = [];

    private readonly byte[] _bdaUniformBytes;
    private readonly SpineUploads _uploads;
    private readonly uint[] _surfaceSampled = new uint[SpinePlan.MaxSurfaces];
    private readonly uint[] _surfaceStorage = new uint[SpinePlan.MaxSurfaces];
    private bool _surfaceTablesDirty = true;

    private Texture? _finalFrame;
    private Texture? _backdropMipTexture;
    private uint _backdropWidth, _backdropHeight;
    private int _finalFrameSamples = 1;

    public SpinePools(GraphicsDevice device, SpinePlan plan)
    {
        _device = device;
        _plan = plan;
        _uploads = new SpineUploads(device);

        _worldMeta = CreateStorageBuffer((uint)plan.WorldMetaBytes);
        _frameArena = CreateStorageBuffer((uint)(16 + Math.Max(4096, plan.FrameArenaBytes)));
        _presence = CreateStorageBuffer((uint)Math.Max(16, plan.KindCount * plan.PresenceWords * 4));
        _scalars = CreateStorageBuffer((uint)Math.Max(16, plan.ScalarBytes));
        _counts = CreateStorageBuffer((uint)Math.Max(16, plan.Inboxes.Count * 4));
        _args = CreateStorageBuffer((uint)Math.Max(16, plan.Doll1Steps.Count * SpinePlan.ArgsStride), indirect: true);

        _componentBuffers = new Buffer[plan.Components.Count];
        for (int i = 0; i < plan.Components.Count; i++)
            _componentBuffers[i] = CreateStorageBuffer((uint)Math.Max(16L, (long)plan.WorldEntities * plan.Components[i].Stride));

        _inboxBuffers = new Buffer[plan.Inboxes.Count];
        for (int i = 0; i < plan.Inboxes.Count; i++)
        {
            _inboxIndex[plan.Inboxes[i].Name] = i;
            _inboxBuffers[i] = CreateStorageBuffer((uint)Math.Max(64, plan.Inboxes[i].Stride * 64));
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

        foreach (SpineBufferPool bp in plan.BufferPools)
        {
            int slots = bp.History ? bp.Count * 2 : bp.Count;
            var arr = new Buffer[slots];
            for (int i = 0; i < slots; i++)
                arr[i] = CreateStorageBuffer(4096);
            _bufferPools[bp.Name] = arr;
            if (bp.History)
                _historyFlipped[bp.Name] = false;
        }

        _bdaUniformBytes = new byte[ListReach.BlockBytes(plan.BdaSlotCount)];
    }

    public IReadOnlyList<Buffer> OutboxBuffers => _outboxBuffers;

    /// <summary>The world meta block; its first word is the GPU spawn cursor, read back to catch a full world.</summary>
    public Buffer WorldMeta => _worldMeta;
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

    /// <summary>Stages every inbox (and its count), scalar and texture the bridge wrote since the last frame.</summary>
    public void Stage(IGpuBridgeBackend bridge, IReadOnlyList<StagedInbox> inboxes, IReadOnlyList<StagedScalar> scalars, IReadOnlyList<StagedTexture> textures)
    {
        foreach (StagedScalar s in scalars)
        {
            if (!_scalarIndex.TryGetValue(s.Name, out SpineScalarSlot? slot))
                continue;
            int bytes = Math.Min(slot.Size, s.Bytes.Length);
            _uploads.Add(_scalars, (uint)slot.Offset, s.Bytes.Span[..bytes]);
        }

        foreach (StagedInbox ib in inboxes)
        {
            if (!_inboxIndex.TryGetValue(ib.Name, out int idx))
                continue;
            SpineInboxSlot slot = _plan.Inboxes[idx];
            if (ib.Count > 0 && ib.Stride != slot.Stride)
                throw new InvalidOperationException($"Spine inbox {ib.Name}: the CPU's rows are {ib.Stride} bytes, the GPU's {slot.Stride}");
            if (_inboxBuffers[idx].Size < (uint)ib.Bytes.Length)
            {
                _inboxBuffers[idx].Dispose();
                _inboxBuffers[idx] = CreateStorageBuffer((uint)Math.Max(ib.Bytes.Length, (int)_inboxBuffers[idx].Size * 2));
            }

            if (ib.Bytes.Length > 0)
                _uploads.Add(_inboxBuffers[idx], 0, ib.Bytes.Span);
            Span<uint> count = [(uint)ib.Count];
            _uploads.Add(_counts, (uint)(slot.CountIndex * 4), MemoryMarshal.AsBytes(count));
        }

        UploadTextures(bridge, textures);
    }

    /// <summary>Records every staged upload in one copy pass and transitions uploaded textures for bindless sampling.</summary>
    public void Flush(CommandBuffer cmd)
    {
        _uploads.Flush(cmd);
        foreach (Texture tex in _uploadedTextures)
            DeviceLayer.BindlessReady(cmd, tex, storage: false);
        _uploadedTextures.Clear();
    }

    public void BindFinalFrame(Texture swapchainTarget, int samples)
    {
        _finalFrame = swapchainTarget;
        _finalFrameSamples = samples == 4 ? 4 : 1;
        EnsurePoolTextures(swapchainTarget.Width, swapchainTarget.Height);
    }

    /// <summary>Every buffer's device address into the global BDA table, at the plan's slots.</summary>
    public void RefreshBdaAddresses(SpineDrawPrep drawPrep)
    {
        if (!DeviceLayer.Addresses)
            return;

        byte[] table = _bdaUniformBytes;
        void Set(int slot, Buffer buffer)
        {
            Span<ulong> dst = MemoryMarshal.Cast<byte, ulong>(table.AsSpan());
            if (slot < dst.Length)
                dst[slot] = DeviceLayer.Address(buffer);
        }

        Set(SpinePlan.WorldMetaSlot, _worldMeta);
        Set(SpinePlan.FrameArenaSlot, _frameArena);
        Set(SpinePlan.PresenceSlot, _presence);
        Set(SpinePlan.ScalarsSlot, _scalars);
        Set(SpinePlan.CountsSlot, _counts);
        Set(SpinePlan.ArgsSlot, _args);
        Set(SpinePlan.OpaqueCommandsSlot, drawPrep.OpaqueCommands);
        Set(SpinePlan.OrderedCommandsSlot, drawPrep.OrderedCommands);
        Set(SpinePlan.OpaqueMeshCommandsSlot, drawPrep.OpaqueMeshCommands);
        Set(SpinePlan.OrderedMeshCommandsSlot, drawPrep.OrderedMeshCommands);
        Set(SpinePlan.DrawCountsSlot, drawPrep.Counts);
        for (int i = 0; i < _plan.Components.Count; i++)
            Set(_plan.Components[i].BdaSlot, _componentBuffers[i]);
        for (int i = 0; i < _plan.Inboxes.Count; i++)
            Set(_plan.Inboxes[i].BdaSlot, _inboxBuffers[i]);
        for (int i = 0; i < _plan.Outboxes.Count; i++)
            Set(_plan.Outboxes[i].BdaSlot, _outboxBuffers[i]);
        for (int i = 0; i < _plan.Lists.Count; i++)
            Set(_plan.Lists[i].BdaSlot, _listBuffers[i]);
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

    /// <summary>The world's presence bits on the device: <c>kind * PresenceWords + id / 32</c>.</summary>
    public ulong PresenceAddress => DeviceLayer.Address(_presence);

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

        return SpineSurfaceGraph.Build(_plan, _surfacePools, _surfaceDepthPools, _finalFrame, _backdropMipTexture, backdropIdx, over);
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
                if (arr[i] is { } existing && existing.Width == w && existing.Height == h)
                    continue;
                arr[i]?.Dispose();
                arr[i] = Texture.Create2D(_device, $"spine:{sp.Name}[{i}]", w, h, fmt,
                    TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler | TextureUsageFlags.ComputeStorageRead | TextureUsageFlags.ComputeStorageWrite,
                    levelCount: mips);
                uint sampledIdx = DeviceLayer.BindlessSampled(arr[i]!);
                uint storageIdx = DeviceLayer.BindlessStorage(arr[i]!);
                uint surfId = nextSurfId + (uint)i;
                if (i < count && surfId < SpinePlan.MaxSurfaces)
                {
                    _surfaceSampled[surfId] = sampledIdx;
                    _surfaceStorage[surfId] = storageIdx;
                    _surfaceTablesDirty = true;
                }
            }

            if (sp.DepthStencil && _surfaceDepthPools.TryGetValue(sp.Name, out Texture?[]? depthArr))
            {
                for (int i = 0; i < depthArr.Length; i++)
                {
                    if (depthArr[i] is { } existing && existing.Width == w && existing.Height == h)
                        continue;
                    depthArr[i]?.Dispose();
                    depthArr[i] = Texture.Create2D(_device, $"spine:{sp.Name}[{i}].depth", w, h, TextureFormat.D32FloatS8Uint,
                        TextureUsageFlags.DepthStencilTarget | TextureUsageFlags.Sampler);
                }
            }
            nextSurfId += (uint)count;
        }
    }

    private void EnsureBackdropMipTexture(uint w, uint h)
    {
        if (_backdropMipTexture is not null && _backdropWidth == w && _backdropHeight == h)
            return;
        _backdropMipTexture?.Dispose();
        _backdropWidth = Math.Max(1u, w);
        _backdropHeight = Math.Max(1u, h);
        uint mips = Math.Min(7u, (uint)Math.Floor(Math.Log2(Math.Max(_backdropWidth, _backdropHeight))) + 1u);
        _backdropMipTexture = Texture.Create2D(_device, "spine:backdrop_mips", _backdropWidth, _backdropHeight,
            TextureFormat.R16G16B16A16Float,
            TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler | TextureUsageFlags.ComputeStorageRead | TextureUsageFlags.ComputeStorageWrite,
            levelCount: mips);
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
                tex?.Dispose();
                tex = isArray
                    ? Texture.Create2DArray(_device, $"spine:tex:{st.Name}", (uint)st.Width, (uint)st.Height, neededLayers,
                        TextureFormat.R8G8B8A8Unorm, TextureUsageFlags.Sampler)
                    : Texture.Create2D(_device, $"spine:tex:{st.Name}", (uint)st.Width, (uint)st.Height,
                        TextureFormat.R8G8B8A8Unorm, TextureUsageFlags.Sampler);
                _namedTextures[st.Name] = tex;
                uint idx = isArray ? DeviceLayer.BindlessSampledArray(tex) : DeviceLayer.BindlessSampled(tex);
                bridge.PublishTextureIndex(st.Name, idx);
            }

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

    private Buffer CreateStorageBuffer(uint bytes, bool indirect = false) =>
        Buffer.Create<byte>(_device, BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite | BufferUsageFlags.GraphicsStorageRead
            | (indirect ? BufferUsageFlags.Indirect : 0), bytes);

    public void Dispose()
    {
        _uploads.Dispose();
        _backdropMipTexture?.Dispose();
        _worldMeta.Dispose();
        _frameArena.Dispose();
        _presence.Dispose();
        _scalars.Dispose();
        _counts.Dispose();
        _args.Dispose();
        foreach (Buffer b in _componentBuffers) b.Dispose();
        foreach (Buffer b in _inboxBuffers) b.Dispose();
        foreach (Buffer b in _outboxBuffers) b.Dispose();
        foreach (Buffer b in _listBuffers) b.Dispose();
        foreach (Buffer[] arr in _bufferPools.Values)
            foreach (Buffer b in arr) b.Dispose();
        foreach (Texture?[] arr in _surfacePools.Values)
            foreach (Texture? t in arr) t?.Dispose();
        foreach (Texture?[] arr in _surfaceDepthPools.Values)
            foreach (Texture? t in arr) t?.Dispose();
        foreach (Texture t in _namedTextures.Values) t.Dispose();
    }
}
