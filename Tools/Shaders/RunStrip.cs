using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The header's run control (Docs/shader-ide.md, "Run control"): PAUSE (lit while paused), STEP, RUN 10 s and RESET
/// acting on the open stack's <see cref="PreviewRun"/>, and the clock it runs on, as frames and seconds since its last reset.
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
        }
    }

    /// <summary>Each frame: the clock's words (with GPU total ms) and the pause button's light.</summary>
    public static void Show(ShaderCodeEditor code, UiNode clock, UiNode pause, PerfTracker? perf = null)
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

        string gpu = perf is { Samples: > 0 }
            ? (perf.TotalDeltaMs is { } d ? $" · {perf.TotalMs:0.00} ms ({(d >= 0 ? "+" : "")}{d:0.00})" : $" · {perf.TotalMs:0.00} ms")
            : "";
        clock.SetText(run is null ? "" : $"frame {run.Ran} · {run.Clock.Time:0.00} s{gpu}");
        pause.Chosen(run?.Paused == true);
    }
}
