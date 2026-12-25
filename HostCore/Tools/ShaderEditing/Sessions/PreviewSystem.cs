using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Every session's preview, after its code views: it follows the box the GPU laid out (the pointer keeping its place
/// on it), the camera, the shapes' handles and the pixel inspector, then the clips read from the texts as typed, the
/// run's clock, the play stand-ins and the preview's own frame.
/// </summary>
internal sealed class PreviewSystem : QuerySystem<SessionEditor, PreviewPlace>
{
    private readonly MoonWorks.Input.Inputs _inputs;

    /// <summary>
    /// A song playing beside the tool (<c>--song</c>): while set, every preview runs on its seconds and beats in place
    /// of the timeline's. A stand-in until the tool plays music properly.
    /// </summary>
    public static Func<(float Seconds, float Beats)>? Music { get; set; }

    public PreviewSystem(MoonWorks.Input.Inputs inputs)
    {
        _inputs = inputs;
        Filter.AllTags(Tags.Get<ShaderSession>()).WithoutAnyTags(Tags.Get<Covered>());
    }

    protected override void OnUpdate()
    {
        // The handles and the inspector make and delete their marks, structural changes: the sessions (a handful) are listed first.
        foreach (Entity session in Query.ToEntityList())
        {
            if (session.GetComponent<SessionEditor>().Code is { } code)
                Step(session, code);
        }
    }

    private void Step(Entity session, ShaderCodeEditor code)
    {
        var laps = TickLaps.Start();
        float delta = Tick.deltaTime;
        IEditorPreview view = code.View;
        PreviewPlace place = Follow(code, session.GetComponent<PreviewPlace>());
        code.Camera.Follow(place.Box);
        view.UseCamera(code.Camera.Camera(place.Box));
        Entity pointerNode = code.PreviewPointer.Entity;
        PointerAt at = pointerNode.TryGetComponent(out PointerAt found) ? found : default;
        Vector2 mouse = at.In(UiLayout.Box(pointerNode));
        bool designing = session.Tags.Has<Designing>(), over = at.Over && !designing && place.Box.HasPoint(mouse);
        code.FollowHandles(place.Box, over ? mouse : null);
        view.UseProbe(ShapeSites.Canvas, code.Handles.Probe);
        bool inspected = code.Inspector.Follow(view, place.Box, code.HandleView(place.Box), code.Handles.Probe, at.Held && over);
        code.ShowInspector();
        laps.Lap("preview: camera, shape handles, inspector");

        // The clips follow the shader's text as it is typed, not the last compile.
        ClipsRead clips = session.GetComponent<ClipsRead>();
        if (clips.Version != code.Version)
        {
            (string joined, clips.Places) = code.Joined();
            clips.Version = code.Version;
            code.Clips.Use(joined);
            code.Tuning.UseStandIns(PlayStandIns.Needed(joined));
        }

        // While the code doesn't have the keys (a press on the preview took them), the play keys are the shader's.
        if (!code.AnyFocused)
            code.StandIns.PressKeys(_inputs);
        // A preview with run control runs the stack on its own clock, which the clips show; others keep the host's time.
        ClipTimeline timeline = code.Timeline;
        timeline.Run = view.Run;
        timeline.Requests = (view as EffectPreview)?.Game?.Requests;
        // Typing and scrolling go before a heavy preview: it gives them the GPU.
        bool typed = _inputs.Keyboard is { AnyPressed: true } or { AnyPressedButton.IsDown: true } && (code.AnyFocused || timeline.Requests is { Types: true });
        if (typed || (_inputs.Mouse.Wheel != 0 && !over))
            view.Run?.Pace.Yield();
        view.Tick(delta);
        timeline.Advance(delta, view.TakesClock ? null : view.Run?.Clock.Time ?? Tick.time);
        (float seconds, float beats) = Music?.Invoke() ?? timeline.Clock;
        Xanadu.Core.Rendering.ShaderClock.Beat = beats;
        view.UseClock(seconds, beats);
        view.UseProbe(ProbeNodes.Window, code.Clips.ProbeWindow);

        if (designing)
            place.Pointer = new Vector2(-1e4f);
        else if (place.Box.HasPoint(mouse))
            place.Pointer = mouse;
        code.StandIns.Update(delta, place.Pointer, place.Box, timeline.Progress, seconds, beats, code.Tuning);
        view.Update(place.Pointer, code.Tuning);
        // Nor while the IDE's world has them (its explorer is typed into).
        bool gameKeys = !code.AnyFocused && !designing && (view as EffectPreview)?.Game?.Requests is not { Types: true };
        // Ctrl+Esc gives the keys back to the code without the mouse (games use Esc alone).
        if (gameKeys && GiveBack(_inputs.Keyboard))
        {
            code.Focus();
            gameKeys = false;
        }
        view.Play(_inputs, keys: gameKeys, buttons: over);
        code.ShowKeys(designing ? null : gameKeys);
        code.ShowRunning(view.Problem);
        code.Clips.Draw();
        laps.Lap("preview: clock, stand-ins, view, clips");

        session.GetComponent<PreviewPlace>() = place;
        session.GetComponent<ClipsRead>() = clips;
        if (inspected || code.MapMoved)
            session.AddTag<CompileNow>();
    }

    /// <summary>
    /// The preview quad follows its box as this frame laid it out, so the shader sees its new size, and the pointer
    /// keeps its place on it as a fraction of it; the clips follow their column.
    /// </summary>
    private static PreviewPlace Follow(ShaderCodeEditor code, PreviewPlace place)
    {
        Rect2 box = code.PreviewArea();
        if (box != place.Box && box.Size.X > 0 && place.Box.Size.X > 0)
            place.Pointer = box.Position + (place.Pointer - place.Box.Position) / place.Box.Size * box.Size;
        if (box != place.Box)
        {
            place.Box = box;
            code.View.Place(box);
        }

        code.Clips.Place();
        return place;
    }

    private static bool GiveBack(MoonWorks.Input.Keyboard keyboard) =>
        keyboard.IsPressed(MoonWorks.Input.KeyCode.Escape)
        && (keyboard.IsDown(MoonWorks.Input.KeyCode.LeftControl) || keyboard.IsDown(MoonWorks.Input.KeyCode.RightControl));
}
