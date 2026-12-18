using Xanadu.Core;
using Xanadu.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// EDIT, PLAY and STOP for a GPU world (Docs/engine.md step 5): EDIT holds the world still for editing; PLAY takes a
/// snapshot of the edited scene world and starts the run from it; STOP puts that snapshot back, held paused in edit
/// mode. Only the snapshot API is used here (<see cref="ISpineWorld.Snapshot"/> / <see cref="ISpineWorld.Restore"/>).
/// </summary>
internal sealed class SceneRun(WorldRun run)
{
    /// <summary>Negative like the run's other fixed slots, clear of the ring's positive ones (<see cref="FrameRing"/>).</summary>
    private const int Slot = -4;
    private bool _has;
    private (MaterialClock Clock, uint Frame)? _snap;

    public bool Editing { get; private set; }

    /// <summary>Whether the run plays from the edited scene's snapshot (PLAY), which STOP puts back.</summary>
    public bool Plays => _has && !Editing;

    public void Edit()
    {
        if (!run.Runs)
            return;
        Editing = true;
        run.HoldForEdit();
    }

    public void Play()
    {
        if (!run.Runs)
            return;
        Editing = false;
        _has = run.Stage.World is { Settled: true } world;
        if (_has)
        {
            run.Stage.World!.Snapshot(Slot);
            run.Mirror?.Snapshot(Slot);
            _snap = (run.Clock, run.Stage.Frame);
        }
        run.StartPlayFromScene();
    }

    public bool Stop()
    {
        if (!run.Runs || !_has || run.Stage.World is not { } world || !world.Restore(Slot))
            return false;
        run.Stage.SceneRestored();
        run.Mirror?.Restore(Slot);
        Editing = true;
        run.HoldRestoredScene(_snap?.Clock ?? default, _snap?.Frame ?? 0u);
        return true;
    }

    /// <summary>The world started over: no snapshot to stop to, and not editing.</summary>
    public void Reset()
    {
        _has = false;
        Editing = false;
        run.Stage.World?.Forget(Slot);
        run.Mirror?.Forget(Slot);
    }
}
