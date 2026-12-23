using System;
using Xanadu.Core;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Ways back through a running world's tape and frame ring (Docs/xslang/spine.md §12.3): seek to a second, -1 s and
/// -1 f back to the kept frame around it, and the ring's reach. A kept snapshot and the frames after it are run again
/// from the nearest one before the target, then the world holds there.
/// </summary>
internal sealed class WorldRewind(WorldRun run, IRunStage stage)
{
    /// <summary>Puts the clock at <paramref name="seconds"/>, paused: back to the kept frame that ran then, or on through kept or new fixed steps.</summary>
    public void Seek(double seconds)
    {
        run.Holding = false;
        run.Pause();
        run.EndCut();
        double due = run.Clock.Time + (run.Left + run.Fast) * (double)PreviewRun.FixedStep;
        if (seconds < due - PreviewRun.FixedStep / 2 || run.Tape.Position < run.Tape.Count)
        {
            if (!Go(run.Tape.At(seconds)))
            {
                (run.Left, run.Fast) = (0, 0);
                return;
            }
            due = Math.Max(due, run.Tape.End);
        }
        run.Fast += (int)Math.Clamp(Math.Round((seconds - due) / PreviewRun.FixedStep), 0, PreviewRun.MostSeekFrames);
    }

    /// <summary>Goes <paramref name="seconds"/> back and holds there. False when nothing kept reaches that far.</summary>
    public bool Back(float seconds) => HoldBack() && Go(run.Tape.At(run.Clock.Time - seconds));

    /// <summary>Goes back one frame from the held one, from the nearest snapshot and its tape, and holds there.</summary>
    public bool BackFrame() => HoldBack() && run.Tape.Position > 1 && Go(run.Tape.Position - 2);

    private bool HoldBack()
    {
        run.Holding = false;
        run.Pause();
        run.EndCut();
        return run.Runs;
    }

    public float ReachStart =>
        run.ResetReplay ? 0f
        : run.Ring.OldestTapeAt is { } oldest ? run.Tape.TimeAt(oldest)
        : run.FromStart ? 0f : run.Tape.TimeAt(run.Tape.Position);

    /// <summary>Runs the kept frames up to and with <paramref name="target"/>, from the world nearest before it, then holds.</summary>
    private bool Go(int target)
    {
        if (target >= run.Tape.Position)
            run.Tape.Go(run.Tape.Position);
        else if (!PutBack(target) && !(run.FromStart && (run.ResetReplay || run.Ring.OldestTapeAt is null or 0) && PutAtStart()))
            return false;
        run.Arm(target - run.Tape.Position + 1);
        return true;
    }

    /// <summary>
    /// Puts back the kept world nearest before tape frame <paramref name="target"/>, or the one kept right at it: the frame
    /// run first on a world put back can't be held (<see cref="ISpineWorld.Settled"/>), so the target is best not that one.
    /// </summary>
    internal bool PutBack(int target)
    {
        if (stage.World is not { } world || (run.Ring.Restore(world, run.Mirror, target - 1) ?? run.Ring.Restore(world, run.Mirror, target)) is not { } restored)
            return false;
        stage.SceneRestored();
        run.NoteRestore(world);
        run.Tape.Go(restored.TapeAt);
        stage.Frame = restored.Frame;
        run.Clock = new MaterialClock(restored.Clock.Time, restored.Clock.Dt);
        // A snapshot keeps the world, not the scalars: the values in force then go back on.
        run.Requests.Put(run.Tape.TunedAt(restored.TapeAt));
        stage.Tune(run.Requests.Set);
        run.Mirror?.Tune(run.Requests.Set);
        return true;
    }

    /// <summary>Starts the world over, its tape to run again from the first frame; false when the tape doesn't start where a new world does.</summary>
    internal bool PutAtStart()
    {
        if (!run.FromStart)
            return false;
        stage.Restart();
        run.Mirror?.Reset();
        run.Tape.Go(0);
        run.Clock = default;
        run.Requests.Unset();
        return true;
    }
}
