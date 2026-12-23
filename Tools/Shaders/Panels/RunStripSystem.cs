using System.Linq;
using System.Collections.Generic;
using Xanadu.Core;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Host;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The run's commands (<see cref="Press"/>), acting on the shown <see cref="IPreviewRun"/>: only ever what the IDE's world
/// asked (<see cref="GameRequests"/>), from its buttons, its keys, or passed on to it for the palette and for <c>--then</c>,
/// whose presses this hands the world in turn (<see cref="IdeWorld.Send"/>). With the frame stopped after a node (run to
/// pass), NODE &lt; and &gt; move the stop. Also the header's GPU time against the frame's budget. All of it reads the
/// tool's session. <c>--pause</c>, <c>--seek</c> and <c>--run-to</c> hold the run on their frame directly: a shot's
/// harness, not a way of asking.
/// </summary>
internal sealed class RunStripSystem(EntityStore store, ShaderToolLayout ui, FooterSystem footer, IdeWorld world) : BaseSystem
{
    /// <summary>What one frame may cost on the GPU: the game's 240 Hz target (<see cref="FrameTarget"/>).</summary>
    private const double BudgetMs = FrameTarget.BudgetMs;

    private bool? _over;

    /// <summary>From <c>--pause=N</c>: the stack pauses once it has run that many frames.</summary>
    public static long? PauseAt { get; set; }

    /// <summary>The frames RUN runs fast: ten seconds of the fixed step.</summary>
    private const int FastFrames = 10 * FrameTarget.Hz;

    /// <summary>
    /// From <c>--then=step:N,run,back,…</c>: pressed in turn after the pause, each once the frames the last asked for
    /// have run, and an <c>:N</c> presses that command N times in turn, each after the one before has settled;
    /// an <c>open:stack</c> opens that stack (its short name) in the editor instead, and a <c>tap</c> or
    /// <c>drag</c> presses the game's bar (<see cref="GameBarSystem.Scripted"/>).
    /// </summary>
    public static Queue<(ToolCommand Command, string? Open, BarScript? Bar)> Then { get; } = new();

    /// <summary>
    /// Reads <c>--then</c>'s list: <c>step:N</c>, <c>run</c>, <c>reset</c>, <c>replay</c>, <c>back</c> (a second),
    /// <c>backframe</c>, <c>snap</c>, <c>restore</c>, <c>tape</c>, <c>play</c> (the open stack becomes the game),
    /// <c>edit</c>/<c>playscene</c>/<c>stopscene</c>/<c>savescene</c> (the scene bar), <c>open:stack</c>,
    /// <c>tap:x:y</c>, <c>rtap:x:y</c> (the right button) and <c>drag:x0:y:x1</c> (on the IDE's world, in its pixels),
    /// <c>type:text</c> (letters, digits and <c>-</c>) and <c>key:Name</c> (a <c>ScanCode</c>, e.g. <c>key:Return</c>) on its
    /// keys, <c>text:words</c> (any characters but a comma, into a text field), <c>pick:path</c> (a file dialog's answer in a shot) and <c>preset:N</c> (the kind of file + FILE adds, by its place).
    /// </summary>
    public static void ThenPress(string list)
    {
        foreach (string[] requested in list.Split(',').Select(one => one.Split(':', 2)))
        {
            if (requested[0] == "open")
            {
                Then.Enqueue((ToolCommand.Code, requested[1], null));
                continue;
            }
            if (requested[0] is "tap" or "rtap" or "drag")
            {
                float[] at = [.. requested[1].Split(':').Select(n => float.Parse(n, System.Globalization.CultureInfo.InvariantCulture))];
                Then.Enqueue((ToolCommand.Code, null, new BarScript(new(at[0], at[1]), new(at.Length > 2 ? at[2] : at[0], at[1]), requested[0] == "rtap" ? 2u : 1u)));
                continue;
            }
            if (requested[0] == "text")
            {
                foreach (char c in requested[1])
                    Then.Enqueue((ToolCommand.Code, null, BarScript.Type(c)));
                continue;
            }
            if (requested[0] is "type" or "key")
            {
                IEnumerable<string> names = requested[0] == "key" ? [requested[1]]
                    : requested[1].Select(c => char.IsDigit(c) ? "D" + c : c == '-' ? "Minus" : char.ToUpperInvariant(c).ToString());
                foreach (string name in names)
                    Then.Enqueue((ToolCommand.Code, null, BarScript.Press(Enum.Parse<MoonWorks.Input.ScanCode>(name))));
                continue;
            }
            if (requested[0] == "pick")
            {
                HostFileDialog.Scripted.Enqueue(requested[1]);
                continue;
            }
            if (requested[0] == "preset")
            {
                FilePresets.Scripted.Enqueue(int.Parse(requested[1]));
                continue;
            }
            ToolCommand command = requested[0] switch
            {
                "step" => ToolCommand.Step,
                "run" => ToolCommand.RunFast,
                "reset" => ToolCommand.Reset,
                "replay" => ToolCommand.Replay,
                "back" => ToolCommand.Rewind,
                "backframe" => ToolCommand.BackFrame,
                "snap" => ToolCommand.Snap,
                "restore" => ToolCommand.Restore,
                "tape" => ToolCommand.Tape,
                "play" => ToolCommand.PlayOpen,
                "edit" => ToolCommand.EditScene,
                "playscene" => ToolCommand.PlayScene,
                "stopscene" => ToolCommand.StopScene,
                "savescene" => ToolCommand.SaveScene,
                "undo" => ToolCommand.WorldUndo,
                "redo" => ToolCommand.WorldRedo,
                "delete" => ToolCommand.WorldDelete,
                "duplicate" => ToolCommand.WorldDuplicate,
                _ => throw new ArgumentException($"--then doesn't know {requested[0]}"),
            };
            int times = requested.Length > 1 ? int.Parse(requested[1]) : 1;
            for (int i = 0; i < times; i++)
                Then.Enqueue((command, null, null));
        }
    }

    /// <summary>From <c>--seek=S</c>: once paused (and after any <see cref="Then"/>), the clock is put at S seconds, as a scrub does.</summary>
    public static double? SeekTo { get; set; }

    /// <summary>From <c>--run-to=pass[:N]</c>: once paused, the frame is stopped after that pass, then moved N nodes on.</summary>
    public static (string Pass, int On)? RunToAt { get; set; }

    public static void Press(ToolCommand command, Entity session)
    {
        IEditorPreview view = session.GetComponent<ShaderPreview>().View;
        if (view.Run is not { } run)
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
                view.Reset();
                break;
            // A Spine world's state (Docs/xslang/spine.md §12.3): kept in one slot, put back by name.
            case ToolCommand.Replay when view is EffectPreview { Spine.Active: true } fx:
                fx.Spine.Run.Replay();
                break;
            case ToolCommand.Rewind when view is EffectPreview { Spine.Active: true } fx:
                if (!fx.Spine.Run.Back(1f))
                    session.AddComponent(new CompileStatus("nothing kept from before the world that was put back", UiRole.Bad));
                break;
            case ToolCommand.BackFrame when view is EffectPreview { Spine.Active: true } fx:
                if (!fx.Spine.Run.BackFrame())
                    session.AddComponent(new CompileStatus("nothing kept from before the held frame", UiRole.Bad));
                break;
            case ToolCommand.Tape when view is EffectPreview { Spine.Active: true } fx:
                (string? path, string? problem) = fx.Spine.Run.Tape.Save(fx.Game?.Stack ?? fx.Label);
                session.AddComponent(path is not null
                    ? new CompileStatus($"tape of {fx.Spine.Run.Tape.Count} frames saved: {path}", UiRole.Good)
                    : new CompileStatus($"tape not saved: {problem}", UiRole.Bad));
                break;
            case ToolCommand.PlayOpen when view is EffectPreview { Game: { } game }:
                game.PlayWaiting();
                break;
            case ToolCommand.Snap when view is EffectPreview { Spine.Active: true } fx:
                fx.Spine.Run.KeepState();
                break;
            case ToolCommand.Restore when view is EffectPreview { Spine.Active: true } fx:
                fx.Spine.Run.RestoreState();
                break;
            // EDIT / PLAY / STOP and SAVE SCENE (Docs/engine.md step 5): the edited scene's snapshot and its file.
            case ToolCommand.EditScene when view is EffectPreview { Spine.Active: true } fx:
                fx.Spine.Run.EditMode();
                break;
            case ToolCommand.PlayScene when view is EffectPreview { Spine.Active: true } fx:
                fx.Spine.Run.PlayMode();
                break;
            case ToolCommand.StopScene when view is EffectPreview { Spine.Active: true } fx:
                if (!fx.Spine.Run.StopMode())
                    session.AddComponent(new CompileStatus("nothing to stop: PLAY first", UiRole.Bad));
                break;
            case ToolCommand.SaveScene when view is EffectPreview { Spine.Active: true } fx:
                if (fx.Spine.Plan is { } plan && SceneStackFiles.NameOf(plan, existingOnly: false) is { } file
                    && fx.Spine.SaveScene(fx.Spine.SceneId, file))
                    fx.Spine.Run.Again();
                else
                    session.AddComponent(new CompileStatus("this stack has no saved scene file (a scene Name = \"path\"; declaration and an indexed SceneId component)", UiRole.Bad));
                break;
            case ToolCommand.NodeBack or ToolCommand.NodeOn when run.Cut is { } at:
                run.RunTo(RunNodes.Step(ShaderSessions.RunNodes(session), at, command == ToolCommand.NodeOn ? 1 : -1));
                break;
        }
    }

    protected override void OnUpdateGroup()
    {
        if (Session.Shown(store) is not { IsNull: false } session)
            return;
        if (session.GetComponent<ShaderPreview>().View is EffectPreview fx && fx.Spine.TakeSceneNotices() is { Count: > 0 } notices)
        {
            SceneNotice shown = notices.LastOrDefault(n => !n.Ok && !n.Warning);
            if (shown == default)
                shown = notices.LastOrDefault(n => n.Warning);
            if (shown == default)
                shown = notices[^1];
            session.AddComponent(new CompileStatus(shown.Message, shown.Ok ? UiRole.Good : shown.Warning ? UiRole.Warn : UiRole.Bad));
        }
        Show(session, Tick.time, footer.Timings);
    }

    /// <summary>Opens the stack <paramref name="name"/> (its short name or path) as the explorer does.</summary>
    private void Open(string name)
    {
        Entity stack = Shelf.All(store).Find(each => Shelf.ShortName(each) == name || Shelf.PathOf(each) == name);
        if (!stack.IsNull)
            Shelf.Places(store).EmitSignal(new OpenStack(Shelf.PathOf(stack)));
    }

    /// <summary>Each frame: <c>--then</c>'s next press, and the clock's words (the GPU's ms against the frame's budget, warning when over).</summary>
    private void Show(Entity session, float clock, PerfTracker perf)
    {
        IPreviewRun? run = session.GetComponent<ShaderPreview>().View.Run;
        if (run is not null && PauseAt is { } at && run.Ran >= at)
        {
            PauseAt = null;
            run.Pause();
        }
        else if (PauseAt is null && !GameBarSystem.Scripting && Then.TryPeek(out var barScript) && barScript.Bar is not null)
        {
            Then.Dequeue();
            GameBarSystem.Scripted.Enqueue(barScript.Bar.Value);
        }
        else if (run is { Paused: true, Busy: false } && PauseAt is null && !GameBarSystem.Scripting && world.Settled && Then.TryDequeue(out var then))
        {
            (ToolCommand command, string? open, BarScript? bar) = then;
            if (open is not null)
                Open(open);
            else if (IdeVerbs.TransportVerb(command) is { } verb)
                world.Send(verb);
        }

        else if (run is { Paused: true, Busy: false } && PauseAt is null && Then.Count == 0 && SeekTo is { } seconds)
        {
            SeekTo = null;
            run.Seek(seconds);
        }
        else if (run is { Paused: true, Busy: false } && PauseAt is null && Then.Count == 0 && SeekTo is null && RunToAt is var (pass, on)
                 && ShaderSessions.RunNodes(session) is { Length: > 0 } nodes && RunNodes.Next(nodes, pass, null) is var first and >= 0)
        {
            RunToAt = null;
            int stop = first;
            for (int k = 0; k < on; k++)
                stop = RunNodes.Step(nodes, stop, 1);
            run.RunTo(stop);
        }

        string gpu = perf is { Samples: > 0 }
            ? $" · {perf.TotalMs:0.00} / {BudgetMs:0.00} ms" + (perf.TotalDeltaMs is { } d ? $" ({(d >= 0 ? "+" : "")}{d:0.00})" : "")
            : "";
        bool over = perf is { Samples: > 0 } && perf.TotalMs > BudgetMs;
        if (_over != over)
        {
            _over = over;
            ui.RunClock.TextColor(UiPaint.Role(over ? UiPaint.Slot.Warn : UiPaint.Slot.TextDim));
        }
        ui.RunClock.SetText(run is null ? "" : gpu.TrimStart(' ', '·'));
    }
}
