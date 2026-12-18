using Xanadu.Core;
using Xanadu.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// SNAP and BACK's one kept world (Docs/xslang/spine.md §12.3): a snapshot in slot 0 with its clock, frame count and
/// music place, put back by the world's carry. The snapshot itself now keeps the clock.
/// </summary>
internal sealed class WorldMarks
{
    private const int SnapSlot = 0;
    private (MaterialClock Clock, uint Frame, SpineMusicRow Music)? _snap;

    public bool Snapped => _snap is not null;

    public bool Keep(ISpineWorld world, IWorldMirror? mirror, MaterialClock clock, uint frame, SpineMusicRow music)
    {
        if (!world.Settled)
            return false;
        world.Snapshot(SnapSlot, now: true);
        mirror?.Snapshot(SnapSlot, now: true);
        _snap = (clock, frame, music);
        return true;
    }

    public (SpineClock Clock, uint Frame, SpineMusicRow Music)? Take(ISpineWorld world, IWorldMirror? mirror)
    {
        if (_snap is not var (clock, frame, music) || !world.Restore(SnapSlot))
            return null;
        mirror?.Restore(SnapSlot);
        SpineClock kept = world.SnapshotInfo(SnapSlot)?.Clock ?? new SpineClock(frame > 0 ? frame - 1 : 0, clock.Time, clock.Dt, 0f);
        return (kept, frame, music);
    }
}
