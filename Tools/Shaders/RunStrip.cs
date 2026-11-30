using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The header's run control (Docs/shader-ide.md, "Run control"): the run toggle (bars while running, a play triangle while paused), STEP, RUN 10 s and RESET
/// acting on the open stack's <see cref="PreviewRun"/>, and the clock it runs on, as frames and seconds since its last reset.
/// With the frame stopped after a node (run to pass), ◀ NODE and NODE ▶ move the stop and the clock says where it is.
/// FIXTURE, on a stack with fixtures, names the one it runs from and moves to the next.
/// </summary>
internal static class RunStrip
{
    /// <summary>From <c>--pause=N</c>: the stack pauses once it has run that many frames.</summary>
    public static long? PauseAt { get; set; }

    /// <summary>The frames RUN runs fast: ten seconds of the fixed step.</summary>
    private const int FastFrames = 600;

    /// <summary>From <c>--then=step:N</c>, <c>--then=run</c> or <c>--then=reset</c>: pressed once, the frame after the pause.</summary>
    public static (ToolCommand Command, int Times)? Then { get; set; }

    /// <summary>From <c>--seek=S</c>: once paused (and after any <see cref="Then"/>), the clock is put at S seconds, as a scrub does.</summary>
    public static double? SeekTo { get; set; }

    /// <summary>From <c>--run-to=pass[:N]</c>: once paused, the frame is stopped after that pass, then moved N nodes on.</summary>
    public static (string Pass, int On)? RunToAt { get; set; }

    public static void Press(ToolCommand command, ShaderCodeEditor code)
    {
        if (code.Run is not { } run)
            return;
        switch (command)
        {
            case ToolCommand.Pause when run.Paused:
                run.Play();
                break;
            case ToolCommand.Pause:
                run.Pause();
                break;
            case ToolCommand.Step:
                run.Step();
                break;
            case ToolCommand.RunFast:
                run.RunFast(FastFrames);
                break;
            case ToolCommand.Reset:
                code.ResetRun();
                break;
            case ToolCommand.NodeBack or ToolCommand.NodeOn when run.Cut is { } at:
                run.RunTo(RunNodes.Step(code.RunNodes(), at, command == ToolCommand.NodeOn ? 1 : -1));
                break;
        }
    }

    /// <summary>Each frame: the clock's words (with GPU total ms) and the pause button's light.</summary>
    public static void Show(ShaderCodeEditor code, ShaderToolLayout ui, float clock, PerfTracker? perf = null)
    {
        PreviewRun? run = code.Run;
        if (run is not null && PauseAt is { } at && run.Ran >= at)
        {
            PauseAt = null;
            run.Pause();
        }
        else if (run is { Paused: true } && PauseAt is null && Then is var (command, times))
        {
            Then = null;
            Press(command, code);
            for (int more = 1; more < times; more++)
                run.Step();
        }

        else if (run is { Paused: true, Fast: 0 } && PauseAt is null && Then is null && SeekTo is { } seconds)
        {
            SeekTo = null;
            run.Seek(seconds);
        }
        else if (run is { Paused: true, Fast: 0 } && PauseAt is null && Then is null && SeekTo is null && RunToAt is var (pass, on)
                 && code.RunNodes() is { Length: > 0 } nodes && RunNodes.Next(nodes, pass, null) is var first and >= 0)
        {
            RunToAt = null;
            int stop = first;
            for (int k = 0; k < on; k++)
                stop = RunNodes.Step(nodes, stop, 1);
            run.RunTo(stop);
        }

        string gpu = perf is { Samples: > 0 }
            ? (perf.TotalDeltaMs is { } d ? $" · {perf.TotalMs:0.00} ms ({(d >= 0 ? "+" : "")}{d:0.00})" : $" · {perf.TotalMs:0.00} ms")
            : "";
        string stopped = "";
        if (run?.Cut is { } cut)
        {
            string?[] nodes = code.RunNodes();
            (int place, int count) = RunNodes.Count(nodes, cut);
            stopped = $"after {(cut < nodes.Length ? nodes[cut] : "?")} ({place}/{count})";
        }

        ui.RunClock.SetText(run is null ? "" : $"frame {run.Ran} · {run.Clock.Time:0.00} s{gpu}");
        ui.CutWords.SetText(stopped);
        ui.CutWords.Hidden(stopped.Length == 0);
        ui.PauseButton.Running(run?.Paused != true, clock);
        StackFixtures fixtures = code.Fixtures;
        ui.FixtureButton.Hidden(fixtures.Names.Length == 0);
        ui.FixtureButton.SetText(fixtures.Running is { } fixture ? $"FIXTURE {fixture}" : "NO FIXTURE");
        ui.FixtureButton.Chosen(fixtures.Running is not null);
        ui.NodeBack.Hidden(run?.Cut is null);
        ui.NodeOn.Hidden(run?.Cut is null);
    }
}
