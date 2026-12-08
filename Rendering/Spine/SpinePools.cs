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
/// Owns all real VRAM pools for a <see cref="SpinePlan"/>:
/// - <c>WorldMeta</c> (BDA slot 0: alive count, component masks, targets, reads, materials, bindless surface tables, mesh entities)
/// - 1-frame <c>FrameArena</c> (BDA slot 1: 16-byte header with live GPU <c>dataBaseAddr</c> + bump payload)
/// - Flat SoA component buffers, Inbox/Outbox buffers, pooled Buffer &amp; Surface Textures (with mips, depth, History swap, and set-4 bindless handles)
/// - Backdrop mip pyramid Texture for Pass Epoch snapshots and MSAA depth targets.
/// </summary>
internal sealed class SpinePools : IDisposable
{
    // Matches SpineAbi.SpineWorldMeta:
    // 16B header + 65536*8B compMasks + 65536*12B (targets, reads, materials) + 256*8B (surfaceSampled, surfaceStorage) + 65536*4B drawOrder + 16384*4B meshEntities + 65536*4B themes
    private const uint SurfaceTablesOffset = 16 + 65536 * 8 + 65536 * 12;
    private const uint WorldMetaBytes = SurfaceTablesOffset + 256 * 8 + 65536 * 4 + 16384 * 4 + 65536 * 4;
    private const uint DefaultComponentCapacity = 4096;
    private const uint DefaultComponentStride = 64;

    private readonly GraphicsDevice _device;
    private readonly SpinePlan _plan;

    private readonly Buffer _worldMeta;
    private readonly Buffer _frameArena;
    private readonly Buffer[] _componentBuffers;
    private readonly Buffer[] _inboxBuffers;
    private readonly Buffer[] _outboxBuffers;
    private readonly Dictionary<string, int> _inboxIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture?[]> _surfacePools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture?[]> _surfaceDepthPools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Buffer[]> _bufferPools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _historyFlipped = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture> _namedTextures = new(StringComparer.Ordinal);
    private readonly HashSet<int> _dirtyCacheGroups = [];

    private readonly ulong[] _bdaAddresses;
    private readonly byte[] _bdaUniformBytes;
    private readonly TransferBuffer _arenaResetStaging;
    private readonly TransferBuffer _surfaceTableStaging;
    private readonly uint[] _surfaceSampled = new uint[256];
    private readonly uint[] _surfaceStorage = new uint[256];
    private bool _surfaceTablesDirty = true;
    private readonly Dictionary<string, byte[]> _scalars = new(StringComparer.Ordinal);

    private Texture? _finalFrame;
    private Texture? _backdropMipTexture;
    private uint _backdropWidth, _backdropHeight;
    private int _finalFrameSamples = 1;
    private uint _entityCount;
    private bool _worldCleared;

    public SpinePools(GraphicsDevice device, SpinePlan plan)
    {
        _device = device;
        _plan = plan;

        _worldMeta = CreateStorageBuffer(WorldMetaBytes);
        _frameArena = CreateStorageBuffer((uint)(16 + Math.Max(4096, plan.FrameArenaBytes)));

        _componentBuffers = new Buffer[plan.Components.Count];
        for (int i = 0; i < plan.Components.Count; i++)
            _componentBuffers[i] = CreateStorageBuffer(DefaultComponentCapacity * DefaultComponentStride);

        _inboxBuffers = new Buffer[plan.Inboxes.Count];
        for (int i = 0; i < plan.Inboxes.Count; i++)
        {
            _inboxIndex[plan.Inboxes[i].Name] = i;
            _inboxBuffers[i] = CreateStorageBuffer((uint)Math.Max(64, plan.Inboxes[i].Capacity * 64));
        }

        _outboxBuffers = new Buffer[plan.Outboxes.Count];
        for (int i = 0; i < plan.Outboxes.Count; i++)
            _outboxBuffers[i] = CreateStorageBuffer((uint)Math.Max(64, plan.Outboxes[i].Capacity * 64));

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
            if (bp.History) _historyFlipped[bp.Name] = false;
        }

        _bdaAddresses = new ulong[plan.BdaSlotCount];
        _bdaUniformBytes = new byte[ListReach.BlockBytes(plan.BdaSlotCount)];
        _arenaResetStaging = TransferBuffer.Create<uint>(device, TransferBufferUsage.Upload, 4);
        _surfaceTableStaging = TransferBuffer.Create<uint>(device, TransferBufferUsage.Upload, 512);

        foreach (SpineCacheGroup g in plan.CachedGroups)
            _dirtyCacheGroups.Add(g.GroupId);
    }

    public IReadOnlyList<Buffer> OutboxBuffers => _outboxBuffers;
    public IReadOnlyDictionary<string, byte[]> Scalars => _scalars;
    public ReadOnlySpan<byte> BdaUniformBytes => _bdaUniformBytes;
    public ulong WorldMetaAddress => DeviceLayer.Addresses ? DeviceLayer.Address(_worldMeta) : 0;
    public uint EntityCount => _entityCount;
    public Texture? FinalFrame => _finalFrame;
    public int FinalFrameSamples => _finalFrameSamples;

    public bool IsDirty(int cacheGroupId) => cacheGroupId < 0 || _dirtyCacheGroups.Contains(cacheGroupId);
    public void ClearDirty(int cacheGroupId) => _dirtyCacheGroups.Remove(cacheGroupId);

    public void ResetFrameArena(CommandBuffer cmd)
    {
        ulong dataBase = DeviceLayer.Addresses ? DeviceLayer.Address(_frameArena) + 16UL : 0UL;
        Span<uint> header = _arenaResetStaging.Map<uint>(cycle: true);
        header[0] = 0u;
        header[1] = (uint)_plan.FrameArenaBytes;
        header[2] = (uint)(dataBase & 0xFFFFFFFFUL);
        header[3] = (uint)(dataBase >> 32);
        _arenaResetStaging.Unmap();

        CopyPass copy = cmd.BeginCopyPass();
        copy.UploadToBuffer(
            new TransferBufferLocation { TransferBuffer = _arenaResetStaging.Handle, Offset = 0 },
            new BufferRegion { Buffer = _frameArena.Handle, Offset = 0, Size = 16 },
            cycle: false);
        if (!_worldCleared)
        {
            _worldCleared = true;
            // Zero WorldMeta header (aliveCount = 0) on first frame
            copy.UploadToBuffer(
                new TransferBufferLocation { TransferBuffer = _arenaResetStaging.Handle, Offset = 0 },
                new BufferRegion { Buffer = _worldMeta.Handle, Offset = 0, Size = 4 },
                cycle: false);
        }
        cmd.EndCopyPass(copy);
    }

    public void FlipHistorySlots()
    {
        foreach (string key in _historyFlipped.Keys)
            _historyFlipped[key] = !_historyFlipped[key];
    }

    public void UploadStaged(
        CommandBuffer cmd,
        IReadOnlyList<StagedInbox> inboxes,
        IReadOnlyList<StagedScalar> scalars,
        IReadOnlyList<StagedTexture> textures)
    {
        foreach (StagedScalar s in scalars)
            _scalars[s.Name] = s.Bytes.ToArray();

        if (inboxes.Count > 0 || scalars.Count > 0)
        {
            foreach (SpineCacheGroup g in _plan.CachedGroups)
                _dirtyCacheGroups.Add(g.GroupId);
        }

        UploadInboxes(cmd, inboxes);
        UploadTextures(cmd, textures);
    }

    public void BindFinalFrame(Texture swapchainTarget, int samples)
    {
        _finalFrame = swapchainTarget;
        _finalFrameSamples = samples == 4 ? 4 : 1;
        EnsurePoolTextures(swapchainTarget.Width, swapchainTarget.Height);
    }

    public void RefreshBdaAddresses()
    {
        if (!DeviceLayer.Addresses)
            return;

        _bdaAddresses[SpinePlan.WorldMetaSlot] = DeviceLayer.Address(_worldMeta);
        _bdaAddresses[SpinePlan.FrameArenaSlot] = DeviceLayer.Address(_frameArena);
        for (int i = 0; i < _plan.Components.Count; i++)
            _bdaAddresses[_plan.Components[i].BdaSlot] = DeviceLayer.Address(_componentBuffers[i]);
        for (int i = 0; i < _plan.Inboxes.Count; i++)
            _bdaAddresses[_plan.Inboxes[i].BdaSlot] = DeviceLayer.Address(_inboxBuffers[i]);
        for (int i = 0; i < _plan.Outboxes.Count; i++)
            _bdaAddresses[_plan.Outboxes[i].BdaSlot] = DeviceLayer.Address(_outboxBuffers[i]);

        Span<ulong> dst = MemoryMarshal.Cast<byte, ulong>(_bdaUniformBytes.AsSpan());
        for (int i = 0; i < _bdaAddresses.Length && i < dst.Length; i++)
            dst[i] = _bdaAddresses[i];
    }

    public void UploadSurfaceTables(CommandBuffer cmd)
    {
        if (!_surfaceTablesDirty)
            return;
        _surfaceTablesDirty = false;
        Span<uint> dst = _surfaceTableStaging.Map<uint>(cycle: true);
        _surfaceSampled.AsSpan().CopyTo(dst[..256]);
        _surfaceStorage.AsSpan().CopyTo(dst.Slice(256, 256));
        _surfaceTableStaging.Unmap();

        CopyPass copy = cmd.BeginCopyPass();
        copy.UploadToBuffer(
            new TransferBufferLocation { TransferBuffer = _surfaceTableStaging.Handle, Offset = 0 },
            new BufferRegion { Buffer = _worldMeta.Handle, Offset = SurfaceTablesOffset, Size = 2048 },
            cycle: false);
        cmd.EndCopyPass(copy);
    }

    public IReadOnlyList<SurfacePassPlan> BuildActiveSurfacePasses()
    {
        if (_finalFrame is null)
            return [];

        bool hasBackdropReader = false;
        foreach (FragmentShaderEntry frag in _plan.Shaders.Fragments)
        {
            if (frag.ReadsBackdrop) { hasBackdropReader = true; break; }
        }

        uint backdropIdx = 0u;
        if (hasBackdropReader)
        {
            EnsureBackdropMipTexture(_finalFrame.Width, _finalFrame.Height);
            backdropIdx = _backdropMipTexture is not null ? DeviceLayer.BindlessSampled(_backdropMipTexture) : 0u;
        }

        return SpineSurfaceGraph.Build(_plan, _surfacePools, _surfaceDepthPools, _finalFrame, _backdropMipTexture, backdropIdx);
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
                if (i < count && surfId < 256u)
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

    private void UploadInboxes(CommandBuffer cmd, IReadOnlyList<StagedInbox> inboxes)
    {
        if (inboxes.Count == 0) return;
        uint totalBytes = 0;
        foreach (StagedInbox ib in inboxes)
            if (_inboxIndex.ContainsKey(ib.Name)) totalBytes += (uint)ib.Bytes.Length;
        if (totalBytes == 0) return;

        using TransferBuffer staging = TransferBuffer.Create<byte>(_device, TransferBufferUsage.Upload, totalBytes);
        Span<byte> dst = staging.Map<byte>(cycle: true);
        uint offset = 0;
        foreach (StagedInbox ib in inboxes)
        {
            if (!_inboxIndex.ContainsKey(ib.Name) || ib.Bytes.Length == 0) continue;
            ib.Bytes.Span.CopyTo(dst.Slice((int)offset, ib.Bytes.Length));
            offset += (uint)ib.Bytes.Length;
        }
        staging.Unmap();

        CopyPass copy = cmd.BeginCopyPass();
        offset = 0;
        foreach (StagedInbox ib in inboxes)
        {
            if (!_inboxIndex.TryGetValue(ib.Name, out int idx) || ib.Bytes.Length == 0) continue;
            if (_inboxBuffers[idx].Size < (uint)ib.Bytes.Length)
            {
                _inboxBuffers[idx].Dispose();
                _inboxBuffers[idx] = CreateStorageBuffer((uint)ib.Bytes.Length);
            }
            copy.UploadToBuffer(
                new TransferBufferLocation { TransferBuffer = staging.Handle, Offset = offset },
                new BufferRegion { Buffer = _inboxBuffers[idx].Handle, Offset = 0, Size = (uint)ib.Bytes.Length },
                cycle: false);
            offset += (uint)ib.Bytes.Length;
            _entityCount = Math.Max(_entityCount, (uint)ib.Count);
        }
        cmd.EndCopyPass(copy);
    }

    private void UploadTextures(CommandBuffer cmd, IReadOnlyList<StagedTexture> textures)
    {
        foreach (StagedTexture st in textures)
        {
            if (st.Pixels.Length == 0) continue;
            if (!_namedTextures.TryGetValue(st.Name, out Texture? tex) || tex.Width != (uint)st.Width || tex.Height != (uint)st.Height)
            {
                tex?.Dispose();
                tex = Texture.Create2D(_device, $"spine:tex:{st.Name}", (uint)st.Width, (uint)st.Height,
                    TextureFormat.R8G8B8A8Unorm, TextureUsageFlags.Sampler);
                _namedTextures[st.Name] = tex;
                _ = DeviceLayer.BindlessSampled(tex);
            }

            using TransferBuffer tb = TransferBuffer.Create<byte>(_device, TransferBufferUsage.Upload, (uint)st.Pixels.Length);
            st.Pixels.Span.CopyTo(tb.Map<byte>(cycle: true));
            tb.Unmap();

            CopyPass copy = cmd.BeginCopyPass();
            copy.UploadToTexture(
                new TextureTransferInfo { TransferBuffer = tb.Handle, Offset = 0, PixelsPerRow = (uint)st.Width, RowsPerLayer = (uint)st.Height },
                new TextureRegion { Texture = tex.Handle, Layer = (uint)st.Layer, W = (uint)st.Width, H = (uint)st.Height, D = 1 },
                cycle: false);
            cmd.EndCopyPass(copy);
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

    private Buffer CreateStorageBuffer(uint bytes) =>
        Buffer.Create<byte>(_device, BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite | BufferUsageFlags.GraphicsStorageRead, bytes);

    public void Dispose()
    {
        _surfaceTableStaging.Dispose();
        _arenaResetStaging.Dispose();
        _backdropMipTexture?.Dispose();
        _worldMeta.Dispose();
        _frameArena.Dispose();
        foreach (Buffer b in _componentBuffers) b.Dispose();
        foreach (Buffer b in _inboxBuffers) b.Dispose();
        foreach (Buffer b in _outboxBuffers) b.Dispose();
        foreach (Buffer[] arr in _bufferPools.Values)
            foreach (Buffer b in arr) b.Dispose();
        foreach (Texture?[] arr in _surfacePools.Values)
            foreach (Texture? t in arr) t?.Dispose();
        foreach (Texture?[] arr in _surfaceDepthPools.Values)
            foreach (Texture? t in arr) t?.Dispose();
        foreach (Texture t in _namedTextures.Values) t.Dispose();
    }
}
