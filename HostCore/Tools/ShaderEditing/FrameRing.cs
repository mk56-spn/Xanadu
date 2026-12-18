using System;
using System.Collections.Generic;
using System.Linq;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The frame ring (Docs/xslang/spine.md §12.3): a snapshot of the world every <see cref="Every"/> frames of the tape,
/// as many as <see cref="Budget"/> bytes hold (2 to 8, slots after SNAP's). With the tape, any frame since RESET can be
/// had again: the nearest snapshot before it, and the frames between (<see cref="WorldRun"/>).
/// </summary>
internal sealed class FrameRing
{
    /// <summary>Frames of the tape between snapshots.</summary>
    private const int Every = 240;

    /// <summary>GPU memory the ring may take, in world copies.</summary>
    private const long Budget = 512L << 20;

    /// <summary>The slots it may use: SNAP keeps slot 0.</summary>
    private const int FirstSlot = 1;
    public const int LastSlot = 8;

    /// <summary>Each snapshot kept: its slot, the tape frame it was taken before and the world's own count then, oldest first.</summary>
    private readonly List<(int Slot, int TapeAt, uint Frame)> _kept = [];
    private int _slots = 2;

    /// <summary>Forgets every snapshot: the tape they belong to started again.</summary>
    public void Clear() => _kept.Clear();

    /// <summary>Forgets what came after tape frame <paramref name="position"/> began: the run goes another way from there.</summary>
    public void DropFrom(int position) => _kept.RemoveAll(k => k.TapeAt > position);

    /// <summary>Sizes the ring for <paramref name="plan"/>'s world.</summary>
    public void Use(SpinePlan plan) => _slots = (int)Math.Clamp(Budget / Math.Max(1L, plan.World.Bytes), 2L, LastSlot);

    /// <summary>Before tape frame <paramref name="tapeAt"/> runs, the world's <paramref name="frame"/>th: takes a snapshot when one is due.</summary>
    public void Before(ISpineWorld world, int tapeAt, uint frame)
    {
        if (!world.Settled || _kept.Exists(k => Math.Abs(k.TapeAt - tapeAt) < Every))
            return;
        while (_kept.Count >= _slots)
            _kept.RemoveAt(0);
        int slot = Enumerable.Range(FirstSlot, _slots).First(s => !_kept.Exists(k => k.Slot == s));
        world.Snapshot(slot);
        _kept.Add((slot, tapeAt, frame));
        _kept.Sort((a, b) => a.TapeAt.CompareTo(b.TapeAt));
    }

    /// <summary>
    /// Puts back the last world kept before tape frame <paramref name="target"/>: the tape frame it is at and its own
    /// count; null when none is that old.
    /// </summary>
    public (int TapeAt, uint Frame)? Restore(ISpineWorld world, int target)
    {
        int at = _kept.FindLastIndex(k => k.TapeAt < target);
        return at >= 0 && world.Restore(_kept[at].Slot) ? (_kept[at].TapeAt, _kept[at].Frame) : null;
    }
}
