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

/// <summary>One scheduled Surface render pass (or Pass Epoch) in topological order.</summary>
internal sealed record SurfacePassPlan(
    string SurfaceName,
    int Epoch,
    Texture ColorTarget,
    Texture? DepthTarget,
    LoadOp LoadOp,
    bool NeedsMsaaDepthCopy,
    bool TriggersBackdropSnapshot,
    Texture? BackdropMipTarget);

/// <summary>
/// Owns all VRAM pools for a <see cref="SpinePlan"/>: WorldMeta, 1-frame Bump Arena, flat SoA component tables,
/// Inbox/Outbox buffers, Surface/Buffer pools (with mips, depth/stencil, and O(1) History swap), and the global
/// BDA address table (uniform slot 3).
/// </summary>
internal sealed class SpinePools : IDisposable
{
    private const uint WorldMetaBytes = 16 + 65536 * 8; // header + 65536 uint64 component masks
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
    private readonly Dictionary<string, Buffer[]> _bufferPools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _historyFlipped = new(StringComparer.Ordinal);
    private readonly HashSet<int> _dirtyCacheGroups = [];

    private readonly ulong[] _bdaAddresses;
    private readonly byte[] _bdaUniformBytes;
    private readonly TransferBuffer _arenaResetStaging;
    private readonly Dictionary<string, byte[]> _scalars = new(StringComparer.Ordinal);

    private Texture? _finalFrame;
    private int _finalFrameSamples = 1;
    private uint _entityCount;

    public SpinePools(GraphicsDevice device, SpinePlan plan)
    {
        _device = device;
        _plan = plan;

        _worldMeta = CreateStorageBuffer(WorldMetaBytes);
        _frameArena = CreateStorageBuffer((uint)Math.Max(4096, plan.FrameArenaBytes));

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
            if (sp.History) _historyFlipped[sp.Name] = false;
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
        Span<uint> zero = _arenaResetStaging.Map<uint>(cycle: false);
        zero[0] = 0;
        zero[1] = (uint)plan.FrameArenaBytes;
        zero[2] = 0;
        zero[3] = 0;
        _arenaResetStaging.Unmap();

        foreach (SpineCacheGroup g in plan.CachedGroups)
            _dirtyCacheGroups.Add(g.GroupId);
    }

    public IReadOnlyList<Buffer> OutboxBuffers => _outboxBuffers;
    public IReadOnlyDictionary<string, byte[]> Scalars => _scalars;
    public ReadOnlySpan<byte> BdaUniformBytes => _bdaUniformBytes;
    public uint EntityCount => _entityCount;
    public Texture? FinalFrame => _finalFrame;
    public int FinalFrameSamples => _finalFrameSamples;

    public bool IsDirty(int cacheGroupId) => cacheGroupId < 0 || _dirtyCacheGroups.Contains(cacheGroupId);
    public void ClearDirty(int cacheGroupId) => _dirtyCacheGroups.Remove(cacheGroupId);
    public void MarkAllCachedDirty()
    {
        foreach (SpineCacheGroup g in _plan.CachedGroups)
            _dirtyCacheGroups.Add(g.GroupId);
    }

    public void ResetFrameArena(CommandBuffer cmd)
    {
        CopyPass copy = cmd.BeginCopyPass();
        copy.UploadToBuffer(
            new TransferBufferLocation { TransferBuffer = _arenaResetStaging.Handle, Offset = 0 },
            new BufferRegion { Buffer = _frameArena.Handle, Offset = 0, Size = 16 },
            cycle: false);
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
        IReadOnlyList<StagedScalar> scalars)
    {
        foreach (StagedScalar s in scalars)
            _scalars[s.Name] = s.Bytes.ToArray();

        if (inboxes.Count == 0)
            return;

        uint totalBytes = 0;
        foreach (StagedInbox ib in inboxes)
        {
            if (_inboxIndex.ContainsKey(ib.Name))
                totalBytes += (uint)ib.Bytes.Length;
        }
        if (totalBytes == 0)
            return;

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

    public void BindFinalFrame(Texture swapchainTarget, int samples)
    {
        _finalFrame = swapchainTarget;
        _finalFrameSamples = samples == 4 ? 4 : 1;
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

        // Pack into ListReach uint4 layout (2 ulong addresses per 16-byte uint4)
        Span<ulong> dst = MemoryMarshal.Cast<byte, ulong>(_bdaUniformBytes.AsSpan());
        for (int i = 0; i < _bdaAddresses.Length && i < dst.Length; i++)
            dst[i] = _bdaAddresses[i];
    }

    public IReadOnlyList<SurfacePassPlan> BuildActiveSurfacePasses()
    {
        if (_finalFrame is null)
            return [];

        bool hasBackdropReader = false;
        foreach (FragmentShaderEntry frag in _plan.Shaders.Fragments)
        {
            if (frag.ReadsBackdrop)
            {
                hasBackdropReader = true;
                break;
            }
        }

        if (!hasBackdropReader)
        {
            return
            [
                new SurfacePassPlan(
                    "FinalFrame", Epoch: 0, _finalFrame, DepthTarget: null,
                    LoadOp.Clear, NeedsMsaaDepthCopy: false, TriggersBackdropSnapshot: false, BackdropMipTarget: null),
            ];
        }

        // Wall #1 Pass Epoch split: Epoch 0 (Clear) -> Backdrop Snapshot -> Epoch 1 (Load)
        return
        [
            new SurfacePassPlan(
                "FinalFrame", Epoch: 0, _finalFrame, DepthTarget: null,
                LoadOp.Clear, NeedsMsaaDepthCopy: false, TriggersBackdropSnapshot: true, BackdropMipTarget: null),
            new SurfacePassPlan(
                "FinalFrame", Epoch: 1, _finalFrame, DepthTarget: null,
                LoadOp.Load, NeedsMsaaDepthCopy: false, TriggersBackdropSnapshot: false, BackdropMipTarget: null),
        ];
    }

    private Buffer CreateStorageBuffer(uint bytes) =>
        Buffer.Create<byte>(_device, BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite | BufferUsageFlags.GraphicsStorageRead, bytes);

    public void Dispose()
    {
        _arenaResetStaging.Dispose();
        _worldMeta.Dispose();
        _frameArena.Dispose();
        foreach (Buffer b in _componentBuffers) b.Dispose();
        foreach (Buffer b in _inboxBuffers) b.Dispose();
        foreach (Buffer b in _outboxBuffers) b.Dispose();
        foreach (Buffer[] arr in _bufferPools.Values)
            foreach (Buffer b in arr) b.Dispose();
        foreach (Texture?[] arr in _surfacePools.Values)
            foreach (Texture? t in arr) t?.Dispose();
    }
}
