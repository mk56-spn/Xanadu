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
        if (target < run.Tape.Position)
        {
            if (stage.World is { } world && run.Ring.Restore(world, run.Mirror, target) is { } restored)
            {
                stage.SceneRestored();
                run.NoteRestore(world);
                run.Tape.Go(restored.TapeAt);
                stage.Frame = restored.Frame;
                run.Clock = new MaterialClock(restored.Clock.Time, restored.Clock.Dt);
                // A snapshot keeps the world, not the scalars: the values in force then go back on.
                run.Requests.Put(run.Tape.TunedAt(restored.TapeAt));
                stage.Tune(run.Requests.Set);
                run.Mirror?.Tune(run.Requests.Set);
            }
            else if (run.FromStart && (run.ResetReplay || run.Ring.OldestTapeAt is null or 0))
            {
                stage.Restart();
                run.Mirror?.Reset();
                run.Tape.Go(0);
                run.Requests.Unset();
            }
            else
                return false;
        }
        else
            run.Tape.Go(run.Tape.Position);
        run.Arm(target - run.Tape.Position + 1);
        return true;
    }
}
