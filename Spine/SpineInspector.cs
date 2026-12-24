using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>One component or tag declared by a loaded <see cref="SpinePlan"/>.</summary>
public readonly record struct SpineKindInfo(string Name, int Kind, int Stride, bool IsTag, string? Module);

/// <summary>One Doll 1 compute step of a loaded <see cref="SpinePlan"/>.</summary>
public readonly record struct SpineStepInfo(string Name, int Index, int Rounds, bool Records, bool Indirect, int FusedRun);

/// <summary>One fused run of Doll 1 steps.</summary>
public readonly record struct SpineFusedInfo(int Index, int Start, int Count, string Name);

/// <summary>Static metadata of a loaded <see cref="SpinePlan"/>, shared across inspection snapshots.</summary>
public sealed record SpinePlanInfo(
    IReadOnlyList<SpineKindInfo> Kinds,
    IReadOnlyList<SpineStepInfo> Steps,
    IReadOnlyList<SpineFusedInfo> FusedRuns,
    int MaxIds,
    int MaxCpuIds,
    int MaxArchetypes,
    long PoolCap,
    int CommandCap,
    int ValueCap,
    int FrameArenaCap,
    long WorldBufferBytes,
    long PoolBufferBytes,
    int ComponentCount,
    int TagCount,
    int InboxCount,
    int OutboxCount,
    int ListCount,
    int BufferCount,
    int SurfacePoolCount,
    int LookCount,
    int PairCount,
    int MeshPairCount);

/// <summary>One live or empty archetype read back from the GPU world.</summary>
public readonly record struct SpineArchetypeInfo(
    int Index,
    int Count,
    int Capacity,
    int RowBytes,
    uint BlockOffset,
    string Components,
    string ComponentsDetailed,
    string Tags);

/// <summary>
/// A non-stalling async readback snapshot of a <see cref="ISpineWorld"/>, taken only while F3's GPU tab is open.
/// </summary>
public sealed record SpineWorldInspection(
    SpinePlanInfo Plan,
    uint Live,
    uint CpuEntities,
    uint SequenceId,
    uint FreeIds,
    uint ArchetypeCount,
    uint PoolCursor,
    uint CommandPeak,
    uint ValuePeak,
    uint FrameArenaUsed,
    uint OpaqueQuads,
    uint OrderedQuads,
    uint MeshDraws,
    uint DrawnQuads,
    IReadOnlyList<SpineArchetypeInfo> Archetypes,
    int SelectedArchetype,
    int[] SelectedEntityIds);

/// <summary>
/// Throttled, fence-gated async readback of a Spine world's archetype table, draw counts, frame arena cursor,
/// and selected archetype's entity IDs. Does nothing when inactive.
/// </summary>
internal sealed class SpineInspector : IDisposable
{
    private const int RingDepth = 2;
    private const int CopyInterval = 10;
    private const int SampleIdCount = 16;
    private const uint HeaderBytes = SpinePlan.MetaHeaderBytes;
    private const uint ArenaHeaderBytes = 8;
    private const uint DrawCountsBytes = 16;
    private const uint SampleIdsBytes = SampleIdCount * 4;
    private const uint FixedBytes = HeaderBytes + ArenaHeaderBytes + DrawCountsBytes + SampleIdsBytes;

    // Archetype record word offsets (SpineWorldAbi).
    private const int ACount = 0, ACap = 1, ABlock = 2, ARowBytes = 3, AKey = 12;
    private const uint LeavingMask = 0x80000000u;

    // World meta header word offsets (SpineAbi's SpineWorldMeta, after ErrorWords).
    private const int E = SpineWorldLayout.ErrorWords;
    private const int WSeq = E, WFree = E + 1, WArch = E + 2, WPool = E + 10, WLive = E + 12, WCmdPeak = E + 14, WValPeak = E + 15;

    private readonly GraphicsDevice _device;
    private readonly SpinePlan _plan;
    private readonly SpinePlanInfo _planInfo;
    private readonly TransferBuffer?[] _slots = new TransferBuffer?[RingDepth];
    private readonly long[] _slotFrame = new long[RingDepth];
    private readonly int[] _slotArchs = new int[RingDepth];
    private readonly int[] _slotSelected = new int[RingDepth];
    private readonly int[] _slotSampleCount = new int[RingDepth];
    private readonly Dictionary<int, (string Components, string Detailed, string Tags)> _sigCache = [];
    private readonly Dictionary<int, (uint Block, int Count)> _lastBlocks = [];

    private bool _active;
    private int _selectedArchetype = -1;
    private int _lastArchCount = 64;
    private long _lastCopyFrame = -CopyInterval;
    private long _lastDrainedFrame = -1;
    private int _nextSlot;
    private int _pendingSlot = -1;
    private long _pendingFrame = -1;

    public SpineInspector(GraphicsDevice device, SpinePlan plan)
    {
        _device = device;
        _plan = plan;
        _planInfo = BuildPlanInfo(plan);
        Array.Fill(_slotFrame, -1L);
        Array.Fill(_slotSelected, -1);
    }

    public SpineWorldInspection? Latest { get; private set; }

    public void Configure(bool active, int selectedArchetype)
    {
        _active = active;
        _selectedArchetype = selectedArchetype;
    }

    public void Drain(long newestCompletedFrame, int cpuEntities)
    {
        if (!_active || newestCompletedFrame <= _lastDrainedFrame)
            return;

        int newest = -1;
        for (int i = 0; i < RingDepth; i++)
        {
            if (_slotFrame[i] > _lastDrainedFrame && _slotFrame[i] <= newestCompletedFrame
                && (newest < 0 || _slotFrame[i] > _slotFrame[newest]))
            {
                newest = i;
            }
        }

        if (newest < 0 || _slots[newest] is not { } tb)
            return;

        _lastDrainedFrame = _slotFrame[newest];
        ReadOnlySpan<byte> mapped = tb.Map<byte>(cycle: false);
        Latest = Parse(mapped, _slotArchs[newest], _slotSelected[newest], _slotSampleCount[newest], (uint)cpuEntities);
        tb.Unmap();
    }

    /// <summary>Captures Epoch 0's draw counts before a later epoch's draw prep clears them.</summary>
    public void CopyDraws(CommandBuffer cmd, SpinePools pools, Buffer drawCounts, long frameIndex)
    {
        if (!_active || frameIndex - _lastCopyFrame < CopyInterval)
            return;

        int slot = PrepareSlot(frameIndex, (int)pools.Tables.Room(SpineWorldCap.Archetypes));
        DeviceLayer.Barrier(cmd);
        CopyPass copy = cmd.BeginCopyPass();
        copy.DownloadFromBuffer(
            new BufferRegion { Buffer = drawCounts.Handle, Offset = 0, Size = DrawCountsBytes },
            new TransferBufferLocation { TransferBuffer = _slots[slot]!.Handle, Offset = HeaderBytes + ArenaHeaderBytes });
        cmd.EndCopyPass(copy);
    }

    private int PrepareSlot(long frameIndex, int archetypes)
    {
        if (_pendingFrame == frameIndex && _pendingSlot >= 0)
            return _pendingSlot;

        int archCap = Math.Min(Math.Max(_lastArchCount + 16, 64), archetypes);
        uint totalBytes = FixedBytes + (uint)(archCap * _plan.World.ArchWords * 4);
        int slot = _nextSlot;
        _nextSlot = (_nextSlot + 1) % RingDepth;
        if (_slots[slot] is null || _slots[slot]!.Size < totalBytes)
        {
            _slots[slot]?.Dispose();
            _slots[slot] = SpineAlloc.Transfer(_device, "spine:inspect", "the world inspection readback", TransferBufferUsage.Download, totalBytes);
        }
        _slotArchs[slot] = archCap;
        _pendingSlot = slot;
        _pendingFrame = frameIndex;
        return slot;
    }

    public void Copy(CommandBuffer cmd, SpinePools pools, long frameIndex)
    {
        if (!_active || frameIndex - _lastCopyFrame < CopyInterval)
            return;
        _lastCopyFrame = frameIndex;

        int slot = PrepareSlot(frameIndex, (int)pools.Tables.Room(SpineWorldCap.Archetypes));
        int archCap = _slotArchs[slot];
        uint archBytes = (uint)(archCap * _plan.World.ArchWords * 4);
        _pendingSlot = -1;
        _pendingFrame = -1;

        int sel = _selectedArchetype;
        int sampleCount = 0;
        ulong sampleSrcOffset = 0;
        if (sel >= 0 && _lastBlocks.TryGetValue(sel, out (uint Block, int Count) info)
            && info.Count > 0 && info.Block != 0xFFFFFFFFu)
        {
            sampleCount = Math.Min(info.Count, SampleIdCount);
            ulong poolOffset = (ulong)_plan.World.Pool + info.Block;
            if (poolOffset + (ulong)(sampleCount * 4) <= (ulong)pools.World.Size)
                sampleSrcOffset = poolOffset;
            else
                sampleCount = 0;
        }

        DeviceLayer.Barrier(cmd);
        DeviceLayer.AutoSync(cmd, false);
        CopyPass copy = cmd.BeginCopyPass();
        copy.DownloadFromBuffer(
            new BufferRegion { Buffer = pools.WorldMeta.Handle, Offset = 0, Size = HeaderBytes },
            new TransferBufferLocation { TransferBuffer = _slots[slot]!.Handle, Offset = 0 });
        copy.DownloadFromBuffer(
            new BufferRegion { Buffer = pools.FrameArena.Handle, Offset = 0, Size = ArenaHeaderBytes },
            new TransferBufferLocation { TransferBuffer = _slots[slot]!.Handle, Offset = HeaderBytes });
        if (sampleCount > 0)
        {
            copy.DownloadFromBuffer(
                new BufferRegion { Buffer = pools.World.Handle, Offset = (uint)sampleSrcOffset, Size = (uint)(sampleCount * 4) },
                new TransferBufferLocation { TransferBuffer = _slots[slot]!.Handle, Offset = HeaderBytes + ArenaHeaderBytes + DrawCountsBytes });
        }
        if (archBytes > 0)
        {
            copy.DownloadFromBuffer(
                new BufferRegion { Buffer = pools.Archetypes.Handle, Offset = 0, Size = archBytes },
                new TransferBufferLocation { TransferBuffer = _slots[slot]!.Handle, Offset = FixedBytes });
        }
        cmd.EndCopyPass(copy);
        DeviceLayer.AutoSync(cmd, true);

        _slotFrame[slot] = frameIndex;
        _slotSelected[slot] = sel;
        _slotSampleCount[slot] = sampleCount;
    }

    private SpineWorldInspection Parse(ReadOnlySpan<byte> data, int copiedArchs, int selected, int sampleCount, uint cpuEntities)
    {
        static uint U32(ReadOnlySpan<byte> d, int byteOffset) => BitConverter.ToUInt32(d.Slice(byteOffset, 4));
        static uint Meta(ReadOnlySpan<byte> d, int word) => U32(d, word * 4);

        uint seq = Meta(data, WSeq), freeTop = Meta(data, WFree), archCount = Meta(data, WArch);
        uint poolCursor = Meta(data, WPool), live = Meta(data, WLive), cmdPeak = Meta(data, WCmdPeak), valPeak = Meta(data, WValPeak);
        uint arenaUsed = U32(data, (int)HeaderBytes);
        int dc = (int)(HeaderBytes + ArenaHeaderBytes);
        uint opaque = U32(data, dc), ordered = U32(data, dc + 4), meshes = U32(data, dc + 8), drawn = U32(data, dc + 12);

        int[] sampleIds = sampleCount > 0 ? new int[sampleCount] : [];
        int sidOff = (int)(HeaderBytes + ArenaHeaderBytes + DrawCountsBytes);
        for (int i = 0; i < sampleCount; i++)
            sampleIds[i] = (int)(U32(data, sidOff + i * 4) & ~LeavingMask);

        _lastArchCount = (int)Math.Min(archCount, (uint)SpineWorldLayout.MostArchetypes);
        int readable = Math.Min(_lastArchCount, copiedArchs);
        int archWords = _plan.World.ArchWords;
        int keyWords = _plan.World.KeyWords;

        var archetypes = new List<SpineArchetypeInfo>(readable);
        _lastBlocks.Clear();
        for (int a = 0; a < readable; a++)
        {
            int baseOff = (int)FixedBytes + a * archWords * 4;
            int count = (int)U32(data, baseOff + ACount * 4);
            int cap = (int)U32(data, baseOff + ACap * 4);
            uint block = U32(data, baseOff + ABlock * 4);
            int rowBytes = (int)U32(data, baseOff + ARowBytes * 4);
            _lastBlocks[a] = (block, count);

            if (!_sigCache.TryGetValue(a, out (string Components, string Detailed, string Tags) sig))
            {
                sig = DecodeSignature(data, baseOff + AKey * 4, keyWords);
                _sigCache[a] = sig;
            }
            archetypes.Add(new SpineArchetypeInfo(a, count, cap, rowBytes, block, sig.Components, sig.Detailed, sig.Tags));
        }

        return new SpineWorldInspection(
            _planInfo, live, cpuEntities, seq, freeTop, archCount, poolCursor, cmdPeak, valPeak,
            arenaUsed, opaque, ordered, meshes, drawn, archetypes, selected, sampleIds);
    }

    private (string Components, string Detailed, string Tags) DecodeSignature(ReadOnlySpan<byte> data, int keyByteOff, int keyWords)
    {
        var comps = new StringBuilder();
        var detailed = new StringBuilder();
        var tags = new StringBuilder();
        // What it was made from, which the key holds as a number, stands before the tags.
        uint prefab = BitConverter.ToUInt32(data.Slice(keyByteOff + (keyWords - 1) * 4, 4));
        tags.AppendJoin(" : ", SpinePrefabSlot.Chain(_plan.Prefabs, prefab).Select(p => p.Name));
        IReadOnlyList<SpineKindInfo> kinds = _planInfo.Kinds;
        for (int k = 0; k < kinds.Count; k++)
        {
            int w = k >> 5;
            if (w >= keyWords - 1)
                break;
            uint word = BitConverter.ToUInt32(data.Slice(keyByteOff + w * 4, 4));
            if (((word >> (k & 31)) & 1u) == 0u)
                continue;
            SpineKindInfo info = kinds[k];
            if (info.IsTag)
            {
                if (tags.Length > 0) tags.Append(", ");
                tags.Append(info.Name);
            }
            else
            {
                if (comps.Length > 0) comps.Append(", ");
                comps.Append(info.Name);
                if (detailed.Length > 0) detailed.Append(", ");
                detailed.Append(info.Name).Append(" (").Append(info.Stride).Append("B)");
            }
        }
        return (comps.ToString(), detailed.ToString(), tags.ToString());
    }

    private static SpinePlanInfo BuildPlanInfo(SpinePlan plan)
    {
        var kinds = new List<SpineKindInfo>(plan.KindCount);
        foreach (SpineComponentSlot c in plan.Components.OrderBy(c => c.Kind))
            kinds.Add(new SpineKindInfo(c.Name, c.Kind, c.Stride, IsTag: false, c.Module));
        foreach (SpineTagBit t in plan.Tags.OrderBy(t => t.Kind))
            kinds.Add(new SpineKindInfo(t.Name, t.Kind, 0, IsTag: true, t.Module));

        var fusedRuns = new SpineFusedInfo[plan.Fused.Count];
        var stepFused = new int[plan.Doll1Steps.Count];
        Array.Fill(stepFused, -1);
        for (int f = 0; f < plan.Fused.Count; f++)
        {
            SpineFusedRun run = plan.Fused[f];
            string name = $"{plan.Doll1Steps[run.Start].Label} … {plan.Doll1Steps[run.Start + run.Count - 1].Label}";
            fusedRuns[f] = new SpineFusedInfo(f, run.Start, run.Count, name);
            for (int i = run.Start; i < run.Start + run.Count && i < stepFused.Length; i++)
                stepFused[i] = f;
        }

        var steps = new SpineStepInfo[plan.Doll1Steps.Count];
        for (int i = 0; i < plan.Doll1Steps.Count; i++)
        {
            Doll1Step s = plan.Doll1Steps[i];
            steps[i] = new SpineStepInfo(s.Label, s.Index, s.Rounds, s.Records, s.Args is not null || s.Batched || s.Prewritten, stepFused[i]);
        }

        long worldBytes = plan.World.Bytes + plan.World.TableBytes + SpinePlan.WorldMetaBytes + plan.FrameArenaBytes;
        long bufferBytes = 0;
        foreach (SpineBufferSlot b in plan.Buffers)
            bufferBytes += b.Bytes;

        return new SpinePlanInfo(
            kinds, steps, fusedRuns,
            plan.World.Ids, plan.CpuEntities, plan.World.Archetypes, plan.World.PoolBytes,
            plan.World.Commands, plan.World.ValueBytes, plan.FrameArenaBytes,
            worldBytes, bufferBytes,
            plan.Components.Count, plan.Tags.Count, plan.Inboxes.Count, plan.Outboxes.Count,
            plan.Lists.Count, plan.Buffers.Count, plan.SurfacePools.Count,
            plan.Shaders.Fragments.Count, plan.Shaders.Pairs.Count, plan.Shaders.Geometry.Count);
    }

    public void Dispose()
    {
        for (int i = 0; i < RingDepth; i++)
        {
            _slots[i]?.Dispose();
            _slots[i] = null;
        }
    }
}
