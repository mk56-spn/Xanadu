using System;
using System.Collections.Generic;
using System.Globalization;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The frame ring (Docs/xslang/spine.md §12.3, Docs/engine.md step 6): a snapshot of the world every
/// <see cref="Every"/> frames of the tape, spilled to host RAM asynchronously and bounded by the RAM budget setting
/// (<c>XANADU_SPINE_RAM_BUDGET_MB</c>, default 1 GiB). A world past <see cref="MostWorldBytes"/> is never kept
/// (<see cref="TooBig"/>): the way back is then its tape from RESET. With the tape, any frame within the ring's reach can be had
/// again: the nearest snapshot at or before it, and the frames between run again (<see cref="WorldRun"/>).
/// </summary>
internal sealed class FrameRing
{
    /// <summary>Frames of the tape between snapshots (one second at the 240 Hz step).</summary>
    public const int Every = 240;

    /// <summary>
    /// The biggest world the ring keeps. Taking one copies all of it on the device and then to the host, in the editor's
    /// own frames: a world of 100 MB passes unnoticed, one of a gigabyte stopped the editor for up to two seconds, every second.
    /// </summary>
    public const long MostWorldBytes = 256L << 20;

    /// <summary>RAM the ring's images may take, in bytes when <see cref="BudgetBytes"/> is read from the environment.</summary>
    public const long DefaultBudgetBytes = 1L << 30;

    public const string BudgetVariable = "XANADU_SPINE_RAM_BUDGET_MB";

    /// <summary>RAM the ring may take, in bytes; set from <c>XANADU_SPINE_RAM_BUDGET_MB</c> at start or by a test.</summary>
    public static long BudgetBytes { get; set; } = ReadBudget();

    /// <summary>The first ring slot: SNAP keeps slot 0 (<see cref="WorldRun"/>), the hold and world-file slots are negative.</summary>
    private const int FirstSlot = 1;

    private readonly record struct Kept(int Slot, int TapeAt, uint Frame);

    /// <summary>Each snapshot kept: its slot, the tape frame it was taken before and the world's own count then, oldest first.</summary>
    private readonly List<Kept> _kept = [];
    private int _nextSlot = FirstSlot;

    /// <summary>Whether the world was too big to keep when a snapshot was last due (<see cref="MostWorldBytes"/>).</summary>
    public bool TooBig { get; private set; }

    /// <summary>How many snapshots the ring holds.</summary>
    public int Count => _kept.Count;

    /// <summary>The earliest tape frame a kept snapshot can start from; null when none is kept.</summary>
    public int? OldestTapeAt => _kept.Count > 0 ? _kept[0].TapeAt : null;

    /// <summary>Bytes the kept RAM images take (compressed).</summary>
    public long RamBytes { get; private set; }

    /// <summary>Bytes the worlds' buffers held before compression.</summary>
    public long RawBytes { get; private set; }

    /// <summary>Forgets every snapshot: the tape they belong to started again.</summary>
    public void Clear(ISpineWorld? world, IWorldMirror? mirror = null)
    {
        foreach (Kept kept in _kept)
        {
            world?.Forget(kept.Slot);
            mirror?.Forget(kept.Slot);
        }
        _kept.Clear();
        (RamBytes, RawBytes, _nextSlot, TooBig) = (0, 0, FirstSlot, false);
    }

    /// <summary>Forgets what came after tape frame <paramref name="position"/> began: the run goes another way from there.</summary>
    public void DropFrom(ISpineWorld? world, IWorldMirror? mirror, int position)
    {
        for (int i = _kept.Count - 1; i >= 0 && _kept[i].TapeAt > position; i--)
        {
            world?.Forget(_kept[i].Slot);
            mirror?.Forget(_kept[i].Slot);
            _kept.RemoveAt(i);
        }
    }

    /// <summary>Before tape frame <paramref name="tapeAt"/> runs, the world's <paramref name="frame"/>th: takes a snapshot when one is due and the last has reached RAM.</summary>
    public void Before(ISpineWorld world, IWorldMirror? mirror, int tapeAt, uint frame)
    {
        if (!world.Settled || _kept.Exists(k => Math.Abs(k.TapeAt - tapeAt) < Every))
            return;
        TooBig = world.SnapshotBytes > MostWorldBytes;
        if (TooBig || _kept.Exists(k => world.SnapshotInfo(k.Slot) is { Spilling: true }))
            return;
        int slot = _nextSlot++;
        world.Snapshot(slot, spill: true);
        mirror?.Snapshot(slot, spill: true);
        // A replay from RESET can take one from before those kept.
        _kept.Insert(_kept.FindLastIndex(k => k.TapeAt < tapeAt) + 1, new Kept(slot, tapeAt, frame));
        Poll(world, mirror);
    }

    /// <summary>
    /// Updates the RAM it holds from the slots and drops the oldest snapshots while it is over its budget (keeping the
    /// newest, the one the run goes on from). Call once a frame; a snapshot spills over a few frames.
    /// </summary>
    public void Poll(ISpineWorld world, IWorldMirror? mirror = null)
    {
        while (true)
        {
            long ram = 0, raw = 0;
            foreach (Kept kept in _kept)
            {
                foreach (SpineSnapshotInfo? info in (ReadOnlySpan<SpineSnapshotInfo?>)[world.SnapshotInfo(kept.Slot), mirror?.SnapshotInfo(kept.Slot)])
                {
                    if (info is not { } held)
                        continue;
                    raw += held.RawBytes;
                    if (held.InRam)
                        ram += held.Bytes;
                }
            }
            (RamBytes, RawBytes) = (ram, raw);
            if (ram <= BudgetBytes || _kept.Count <= 1)
                return;
            world.Forget(_kept[0].Slot);
            mirror?.Forget(_kept[0].Slot);
            _kept.RemoveAt(0);
        }
    }

    /// <summary>The last tape frame a kept snapshot can start from that is before <paramref name="frame"/>; null when none is.</summary>
    public int? KeptBefore(int frame) => _kept.FindLastIndex(k => k.TapeAt < frame) is >= 0 and var at ? _kept[at].TapeAt : null;

    /// <summary>The snapshot put back: its tape frame, the world's own count and the clock it last ran at.</summary>
    public readonly record struct Restored(int TapeAt, uint Frame, SpineClock Clock);

    /// <summary>
    /// Puts back the last world kept at or before tape frame <paramref name="target"/>; null when none reaches it.
    /// </summary>
    public Restored? Restore(ISpineWorld world, IWorldMirror? mirror, int target)
    {
        int at = _kept.FindLastIndex(k => k.TapeAt <= target);
        if (at < 0 || !world.Restore(_kept[at].Slot))
            return null;
        mirror?.Restore(_kept[at].Slot);
        Kept kept = _kept[at];
        SpineClock clock = world.SnapshotInfo(kept.Slot)?.Clock ?? default;
        return new Restored(kept.TapeAt, kept.Frame, clock);
    }

    private static long ReadBudget()
    {
        if (long.TryParse(Environment.GetEnvironmentVariable(BudgetVariable), NumberStyles.Integer, CultureInfo.InvariantCulture, out long mb)
            && mb > 0)
            return mb << 20;
        return DefaultBudgetBytes;
    }
}
