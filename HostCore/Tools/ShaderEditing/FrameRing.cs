using System;
using System.Collections.Generic;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The frame ring (Docs/xslang/spine.md §12.3): a snapshot of the world every <see cref="Every"/> frames of the tape,
/// as many as <see cref="Budget"/> bytes hold (2 to 8, slots after SNAP's), and the tape between them. Going back
/// puts the last snapshot at or before the frame wanted back, replays the tape from there up to it, and holds there
/// (<see cref="Arrived"/>): any frame since RESET, as far back as the ring reaches, without a snapshot a frame.
/// </summary>
internal sealed class FrameRing
{
    /// <summary>Frames of the tape between snapshots.</summary>
    private const int Every = 240;

    /// <summary>GPU memory the ring may take, in world copies.</summary>
    private const long Budget = 512L << 20;

    /// <summary>The first slot the ring uses: SNAP keeps slot 0.</summary>
    private const int FirstSlot = 1;

    /// <summary>Each snapshot kept: its slot and the tape frame it was taken at the start of, oldest first.</summary>
    private readonly List<(int Slot, int TapeAt)> _kept = [];
    private int _slots = 2;
    private int _next;

    /// <summary>How far back the ring reaches, in tape frames from its start; null with nothing kept.</summary>
    public int? Oldest => _kept.Count > 0 ? _kept[0].TapeAt : null;

    /// <summary>Forgets every snapshot: the tape they belong to started again.</summary>
    public void Clear() => _kept.Clear();

    /// <summary>Sizes the ring for <paramref name="plan"/>'s world.</summary>
    public void Use(SpinePlan plan) => _slots = (int)Math.Clamp(Budget / Math.Max(1L, plan.World.Bytes), 2L, 8L);

    /// <summary>Before frame <paramref name="tapeAt"/> of the tape runs live: takes a snapshot when one is due.</summary>
    public void Before(ISpineWorld world, int tapeAt)
    {
        if (tapeAt % Every != 0 || (_kept.Count > 0 && _kept[^1].TapeAt >= tapeAt))
            return;
        if (_kept.Count >= _slots)
            _kept.RemoveAt(0);
        int slot = FirstSlot + _next++ % _slots;
        _kept.RemoveAll(k => k.Slot == slot);
        world.Snapshot(slot);
        _kept.Add((slot, tapeAt));
    }

    /// <summary>
    /// Goes back to tape frame <paramref name="target"/>: the world from the last snapshot at or before it, the tape
    /// replaying up to it. False when the ring doesn't reach that far.
    /// </summary>
    public bool Back(ISpineWorld world, InputTape tape, int target)
    {
        int at = _kept.FindLastIndex(k => k.TapeAt <= target);
        if (at < 0 || !world.Restore(_kept[at].Slot))
            return false;
        _kept.RemoveRange(at + 1, _kept.Count - at - 1);
        tape.ReplayTo(_kept[at].TapeAt, target);
        return true;
    }
}
