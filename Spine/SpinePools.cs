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

    private readonly Buffer _frameArena;
    private Buffer _world;
    private readonly Buffer _scalars;
    private readonly Buffer _counts;
    private readonly uint[] _inboxCounts;
    private readonly int _bufferCountsOffset;
    private readonly Buffer _args;
    private readonly Buffer[] _inboxBuffers;
    private readonly Buffer[] _outboxBuffers;
    private Buffer? _sceneScratch;
    private int _sceneScratchWords, _sceneScratchWanted;
    private readonly Dictionary<string, int> _inboxIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SpineScalarSlot> _scalarIndex = new(StringComparer.Ordinal);

    private readonly byte[] _bdaUniformBytes;
    private readonly SpineUploads _uploads;
    private readonly SpineSidePools _side;
    private readonly SpineSurfaces _surfaces;
    private long _poolBytes;

    public SpinePools(GraphicsDevice device, SpinePlan plan, SpineRetire retire)
    {
        (_device, _plan, _retire) = (device, plan, retire);
        _poolBytes = plan.World.PoolBytes;
        uint worldBytes = SpineAlloc.WorldBufferBytes(plan.World, _poolBytes);
        _uploads = new SpineUploads(device, retire);
        _side = new SpineSidePools(device, plan, _uploads, retire);

        Meta = new SpineWorldMeta(CreateStorageBuffer("world meta", SpinePlan.WorldMetaBytes), _uploads);
        _frameArena = CreateStorageBuffer("frame arena", (uint)(16 + Math.Max(4096, plan.FrameArenaBytes)));
        _world = CreateStorageBuffer("world buffer", worldBytes);
        Tables = new SpineWorldTables(device, plan.World, _uploads, retire);
        _scalars = CreateStorageBuffer("scalars", (uint)Math.Max(16, plan.ScalarBytes));
        _bufferCountsOffset = plan.Inboxes.Count;
        _inboxCounts = new uint[Math.Max(4, plan.Inboxes.Count)];
        int countsWords = Math.Max(4, plan.Inboxes.Count + plan.Buffers.Count);
        _counts = CreateStorageBuffer("inbox counts", (uint)(countsWords * 4));
        _args = CreateStorageBuffer("args table", (uint)(plan.ArgsCount * SpinePlan.ArgsStride), indirect: true);

        _inboxBuffers = new Buffer[plan.Inboxes.Count];
        for (int i = 0; i < plan.Inboxes.Count; i++)
        {
            _inboxIndex[plan.Inboxes[i].Name] = i;
            uint inboxBytes = (uint)Math.Max(64, plan.Inboxes[i].Stride * 64);
            _inboxBuffers[i] = CreateStorageBuffer($"inbox {plan.Inboxes[i].Name}", inboxBytes, gpuFilled: false);
            // Rows past this frame's count are readable too: a reused allocation must not hand the shader another world's rows.
            _uploads.AddZeros(_inboxBuffers[i], 0, (uint)inboxBytes);
            _uploads.Touch(_inboxBuffers[i]);
        }

        _outboxBuffers = new Buffer[plan.Outboxes.Count];
        for (int i = 0; i < plan.Outboxes.Count; i++)
        {
            // Each starts zeroed: a reused device allocation holds another world's rows, and an outbox the GPU only
            // writes some slots of (a ring, or rows a system skipped) would otherwise hand the host stale rows.
            uint outboxBytes = (uint)Math.Max(16L, (long)plan.Outboxes[i].Capacity * plan.Outboxes[i].Stride);
            _outboxBuffers[i] = CreateStorageBuffer($"outbox {plan.Outboxes[i].Name}", outboxBytes, gpuFilled: false);
            _uploads.AddZeros(_outboxBuffers[i], 0, (uint)outboxBytes);
            _uploads.Touch(_outboxBuffers[i]);
        }

        Lists = new SpineListPools(device, plan, _uploads, retire);

        foreach (SpineScalarSlot s in plan.Scalars)
            _scalarIndex[s.Name] = s;

        _surfaces = new SpineSurfaces(device, plan, retire, _uploads, Meta.Buffer);
        Buffers = new SpineBuffers(device, plan.Buffers, _uploads);
        Buffers.StageRowCounts(_uploads, _counts, _bufferCountsOffset);
        Lists.Readable(Buffers);
        _side.Events.Readable(Buffers);
        _side.Relations.Readable(Buffers);
        if (plan.SceneScratchSlot >= 0)
        {
            // The scene scratch starts at its state area's words; the GPU clears that area in the init pass.
            _sceneScratchWords = SceneScratchBaseWords;
            _sceneScratch = CreateStorageBuffer("scene scratch", (uint)(SceneScratchBaseWords * 4));
            _uploads.AddZeros(_sceneScratch, 0, SceneScratchBaseWords * 4);
        }

        _bdaUniformBytes = new byte[ListReach.BlockBytes(plan.BdaSlotCount)];
    }

    public IReadOnlyList<Buffer> OutboxBuffers => _outboxBuffers;

    /// <summary>Words the scene scratch keeps before its data area (its state; the GPU clears them).</summary>
    private const int SceneScratchBaseWords = 64;

    /// <summary>The plan's <c>pool Buffer</c>s.</summary>
    public SpineBuffers Buffers { get; }

    public SpineWorldMeta Meta { get; }
    public Buffer WorldMeta => Meta.Buffer;
    public Buffer World => _world;
    public SpineWorldTables Tables { get; }
    public Buffer Entities => Tables.Entities;
    public Buffer Archetypes => Tables.Archetypes;
    /// <summary>The heap pool's current capacity: the plan's declared bytes at first, grown by <see cref="ReplaceWorld"/>.</summary>
    public long PoolBytes => _poolBytes;
    public Buffer FrameArena => _frameArena;
    /// <summary>The carry pass's table, the first frame of a keeping load (<see cref="SpineCarry"/>).</summary>
    public Buffer? CarryTable { get; set; }
    public SpineListPools Lists { get; }
    public Buffer ListBuffer(int list) => Lists[list];
    public ulong ListAddress(int list) => DeviceLayer.Address(Lists[list]);
    public Buffer? BufferOf(string name) => Buffers.Of(name);
    public ulong BufferAddress(string name) => Buffers.Of(name) is { } buffer ? DeviceLayer.Address(buffer) : 0UL;
    public Buffer? RelationRows(string name) => _side.Relations.Rows(name);
    public Texture? DrawnSurface(string name, int index) => _surfaces.Drawn(name, index);
    public Texture?[]? SurfaceSlots(string name) => _surfaces.Slots(name);
    public bool HistoryFlipped(string name) => _surfaces.HistoryFlipped(name);
    public ReadOnlySpan<byte> BdaUniformBytes => _bdaUniformBytes;
    public Buffer Args => _args;
    public Texture? FinalFrame => _surfaces.FinalFrame;
    public int FinalFrameSamples => _surfaces.FinalFrameSamples;

    private void ResetFrameArena()
    {
        ulong dataBase = DeviceLayer.Addresses ? DeviceLayer.Address(_frameArena) + 16UL : 0UL;
        Span<uint> header = stackalloc uint[4];
        header[0] = 0u;
        header[1] = (uint)_plan.FrameArenaBytes;
        header[2] = (uint)(dataBase & 0xFFFFFFFFUL);
        header[3] = (uint)(dataBase >> 32);
        _uploads.Add(_frameArena, 0, MemoryMarshal.AsBytes(header));
    }

    public void FlipHistorySlots() => _surfaces.FlipHistorySlots();

    /// <summary>Makes the scene scratch hold at least <paramref name="words"/> words at the next frame.</summary>
    public void ReserveSceneScratch(int words)
    {
        if (_plan.SceneScratchSlot >= 0 && words > 0)
            _sceneScratchWanted = Math.Max(_sceneScratchWanted, words);
    }

    /// <summary>Grows the scene scratch to the size the host reserved, clearing its state words in the new buffer.</summary>
    public void CommitSceneScratch()
    {
        if (_sceneScratch is null || _sceneScratchWanted <= _sceneScratchWords)
            return;
        int words = _sceneScratchWanted;
        long bytes = (long)words * 4;
        if (bytes > uint.MaxValue)
            throw SpineWorldFullException.TooLarge("the scene scratch buffer", bytes);
        Buffer next = CreateStorageBuffer("scene scratch", (uint)bytes);
        _uploads.AddZeros(next, 0, SceneScratchBaseWords * 4);
        _retire.Defer(_sceneScratch);
        (_sceneScratch, _sceneScratchWords) = (next, words);
    }

    /// <summary>Sets a History pool's parity (a snapshot or carry put back).</summary>
    public void SetHistoryFlipped(string name, bool flipped) => _surfaces.SetHistoryFlipped(name, flipped);

    /// <summary>Stages one mip level of a materialized snapshot texture for upload.</summary>
    public void StageTextureUpload(Texture target, uint mip, uint width, uint height, ReadOnlySpan<byte> bytes) =>
        _uploads.AddTexture(target, 0u, mip, width, height, bytes);

    /// <summary>Stages a frame's own rows, an empty frame arena and event streams, for a world that isn't held (<see cref="SpineUploads.OfFrame"/>).</summary>
    public void Stage(SpineKeptFrame frame)
    {
        _uploads.OfFrame = true;
        foreach (StagedScalar s in frame.Scalars)
        {
            if (!_scalarIndex.TryGetValue(s.Name, out SpineScalarSlot? slot))
                continue;
            int bytes = Math.Min(slot.Size, s.Bytes.Length);
            _uploads.Add(_scalars, (uint)slot.Offset, s.Bytes.Span[..bytes]);
        }
        StageInboxes(frame);
        _side.Events.Stage(_uploads);
        Buffers.Stage(frame.Buffers);
        ResetFrameArena();
        _uploads.OfFrame = false;
    }

    /// <summary>Stages a frame's inbox rows and every inbox's count (0 if unwritten): again for a held frame, whose buffers a later one may have replaced.</summary>
    public void StageInboxes(SpineKeptFrame frame)
    {
        Array.Clear(_inboxCounts);
        foreach (StagedInbox ib in frame.Inboxes)
        {
            if (!_inboxIndex.TryGetValue(ib.Name, out int idx))
                continue;
            SpineInboxSlot slot = _plan.Inboxes[idx];
            if (ib.Count > 0 && ib.Stride != slot.Stride)
                throw new InvalidOperationException($"Spine inbox {ib.Name}: the CPU's rows are {ib.Stride} bytes, the GPU's {slot.Stride}");
            if (_inboxBuffers[idx].Size < (uint)ib.Bytes.Length)
            {
                _retire.Defer(_inboxBuffers[idx]);
                _inboxBuffers[idx] = CreateStorageBuffer($"inbox {ib.Name}", (uint)Math.Max(ib.Bytes.Length, (long)_inboxBuffers[idx].Size * 2), gpuFilled: false);
                _uploads.Touch(_inboxBuffers[idx]);
                (bool ofFrame, _uploads.OfFrame) = (_uploads.OfFrame, false); // The new buffer's rest is zero whether or not this frame runs now.
                _uploads.AddZeros(_inboxBuffers[idx], (uint)ib.Bytes.Length, _inboxBuffers[idx].Size - (uint)ib.Bytes.Length);
                _uploads.OfFrame = ofFrame;
            }

            if (ib.Bytes.Length > 0)
                _uploads.Add(_inboxBuffers[idx], 0, ib.Bytes.Span);
            _inboxCounts[slot.CountIndex] = (uint)ib.Count;
        }
        // An inbox carries one frame's rows: one the CPU didn't write this frame is empty, not last frame's rows again.
        if (_plan.Inboxes.Count > 0)
            _uploads.Add(_counts, 0, MemoryMarshal.AsBytes(_inboxCounts.AsSpan(0, _plan.Inboxes.Count)));
    }

    public void UploadTextures(IGpuBridgeBackend bridge, IReadOnlyList<StagedTexture> textures) => _surfaces.UploadTextures(bridge, textures);

    /// <summary>Maps every staged upload in and readies uploaded textures for bindless sampling; the writes' chunk list (<see cref="SpineUploads.Flush"/>).</summary>
    public (ulong List, uint Chunks) Flush(CommandBuffer cmd, bool again)
    {
        (ulong, uint) writes = _uploads.Flush(cmd, again);
        _surfaces.ReadyUploaded(cmd);
        return writes;
    }

    public void BindFinalFrame(CommandBuffer cmd, Texture swapchainTarget, int samples) => _surfaces.BindFinalFrame(cmd, swapchainTarget, samples);

    /// <summary>Every buffer's device address into the global BDA table, at the plan's slots.</summary>
    public void RefreshBdaAddresses(SpineDrawStreams draws)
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

        Set(SpinePlan.WorldMetaSlot, Meta.Buffer);
        Set(SpinePlan.FrameArenaSlot, _frameArena);
        Set(SpinePlan.WorldSlot, _world);
        Set(SpinePlan.CommandsSlot, Tables.CommandStream);
        Set(SpinePlan.EntitiesSlot, Tables.Entities);
        Set(SpinePlan.ArchsSlot, Tables.Archetypes);
        Set(SpinePlan.ValuesSlot, Tables.Values);
        Set(SpinePlan.FoldSlot, Tables.Fold);
        Set(SpinePlan.ChangesSlot, Tables.Changes);
        Set(SpinePlan.ScalarsSlot, _scalars);
        Set(SpinePlan.CountsSlot, _counts);
        Set(SpinePlan.ArgsSlot, _args);
        Set(SpinePlan.OpaqueCommandsSlot, draws.QuadCommands);
        Set(SpinePlan.OrderedCommandsSlot, draws.QuadCommands, draws.OrderedQuadsOffset);
        Set(SpinePlan.OpaqueMeshCommandsSlot, draws.MeshCommands);
        Set(SpinePlan.OrderedMeshCommandsSlot, draws.MeshCommands, draws.OrderedMeshesOffset);
        Set(SpinePlan.DrawCountsSlot, draws.Counts);
        Set(SpinePlan.MeshletsSlot, draws.MeshletRecords);
        for (int i = 0; i < _plan.Inboxes.Count; i++)
            Set(_plan.Inboxes[i].BdaSlot, _inboxBuffers[i]);
        for (int i = 0; i < _plan.Outboxes.Count; i++)
            Set(_plan.Outboxes[i].BdaSlot, _outboxBuffers[i]);
        Lists.Addresses((slot, buffer) => Set(slot, buffer));
        _side.Addresses((slot, buffer) => Set(slot, buffer));
        Buffers.Addresses((slot, buffer) => Set(slot, buffer));
        if (CarryTable is { } carry) Set(SpinePlan.CarrySlot, carry);
        if (_plan.SceneScratchSlot >= 0 && _sceneScratch is not null)
            Set(_plan.SceneScratchSlot, _sceneScratch);
    }

    public void StageSurfaceTables() => _surfaces.StageTables();

    /// <summary>Refreshes named textures' bindless indices after allocations (<see cref="SpineSurfaces.RefreshNamedTextures"/>); updates <c>textFont</c> this frame if the font moved.</summary>
    public void RefreshNamedTextures(IGpuBridgeBackend bridge)
    {
        if (_surfaces.RefreshNamedTextures(bridge) is { } fontIndex && _scalarIndex.TryGetValue(SpineFontStrip.Scalar, out SpineScalarSlot? slot))
            _uploads.Add(_scalars, (uint)slot.Offset, MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref fontIndex, 1)));
    }

    /// <summary>Stages bytes into <paramref name="target"/> for the next frame's upload scatter (a snapshot put back from RAM).</summary>
    public void StageUpload(Buffer target, byte[] bytes)
    {
        if (bytes.Length % 4 != 0)
            throw new InvalidOperationException($"a snapshot buffer of {bytes.Length} bytes is not whole words");
        _uploads.Add(target, 0, bytes);
        _uploads.Touch(target);
    }

    /// <summary>The world's meta block (cursor, targets, …) on the device.</summary>
    public ulong WorldMetaAddress => DeviceLayer.Address(Meta.Buffer);

    /// <summary>The world's archetype storage on the device (<see cref="SpineWorldLayout"/>).</summary>
    public ulong WorldAddress => DeviceLayer.Address(_world);

    public IReadOnlyList<SurfacePassPlan> BuildActiveSurfacePasses(bool over) => _surfaces.BuildPasses(over);

    /// <summary>
    /// Swaps in a bigger world buffer, copied whole from the old one on <paramref name="cmd"/> first: the layout puts the
    /// heap pool last, so every region's offset is the same in both; the old buffer retires once the copy's frame is done.
    /// </summary>
    public void ReplaceWorld(CommandBuffer cmd, Buffer next, long poolBytes)
    {
        Buffer old = _world;
        long added = (long)next.Size - old.Size;
        if (added > int.MaxValue)
            throw SpineWorldFullException.TooLarge("the world buffer growth", next.Size);
        CopyPass copy = cmd.BeginCopyPass();
        SpineCarry.CopyWorldWhole(copy, old, next);
        cmd.EndCopyPass(copy);
        _world = next;
        _poolBytes = poolBytes;
        _retire.Defer(old);
        // The grown tail holds no old bytes: zero it, so new pool blocks start clear like a fresh world's.
        if (added > 0)
            _uploads.AddZeros(next, old.Size, (uint)added);
        _uploads.Touch(next);
    }

    /// <summary>Takes in what a finished frame reported nearly or past full (<see cref="SpineWorldCap"/>), to grow before the next.</summary>
    public void Reported(ReadOnlySpan<uint> header, long run)
    {
        Tables.Took(header);
        _side.Reported(header, run);
        if (header[(int)SpineWorldCap.Buffers] is > 0u and var buffers && run >= Buffers.GrownAtRun)
            Buffers.Schedule(buffers);
    }

    /// <summary>Makes room for what a held playback asked for.</summary>
    public void MakeRoom(ReadOnlySpan<uint> errors)
    {
        Tables.MakeRoom(errors);
        if (errors[(int)SpineWorldCap.Relations] is > 0u and var relation)
            _side.Relations.MakeRoom(relation);
    }

    /// <summary>Makes room for all of another world, about to be put here.</summary>
    public void Fit(ISpineState from)
    {
        Tables.Fit(from);
        _side.Relations.Fit(from);
        Buffers.Fit(from);
    }

    /// <summary>
    /// Makes what is nearly full bigger for the frame about to run, holding what it held, and clears what reported it;
    /// the indexes that are empty until they are built again.
    /// </summary>
    public IReadOnlyList<string> Grow(CommandBuffer cmd, long run)
    {
        Tables.Grow(cmd);
        Lists.Fit(Tables.Ids, Buffers);
        IReadOnlyList<string> emptied = _side.Grow(cmd, Buffers, Meta, Tables.Ids, run);
        if (Buffers.Grow(cmd, _retire, _counts, _bufferCountsOffset, run))
            Meta.ClearError(SpineWorldCap.Buffers);
        return emptied;
    }

    /// <summary>A storage buffer; one the GPU fills itself is touched (<see cref="SpineUploads.Touch"/>), an inbox the CPU fills each frame isn't.</summary>
    private Buffer CreateStorageBuffer(string what, uint bytes, bool indirect = false, bool gpuFilled = true)
    {
        Buffer made = SpineAlloc.Buffer(_device, $"spine:{what}", what, bytes, BufferUsageFlags.ComputeStorageRead
            | BufferUsageFlags.ComputeStorageWrite | BufferUsageFlags.GraphicsStorageRead | (indirect ? BufferUsageFlags.Indirect : 0));
        if (gpuFilled)
            _uploads.Touch(made);
        return made;
    }

    public void Dispose()
    {
        _uploads.Dispose(); _surfaces.Dispose(); Buffers.Dispose();
        Meta.Buffer.Dispose(); _frameArena.Dispose(); _world.Dispose(); Tables.Dispose();
        _scalars.Dispose(); _counts.Dispose(); _args.Dispose(); _side.Dispose();
        foreach (Buffer b in _inboxBuffers) b.Dispose();
        foreach (Buffer b in _outboxBuffers) b.Dispose();
        Lists.Dispose();
        _sceneScratch?.Dispose();
    }
}
