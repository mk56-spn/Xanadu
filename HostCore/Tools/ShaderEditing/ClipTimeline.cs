using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core.Timeline;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Timeline;
using Color = Xanadu.Core.Maths.Color;
using Rect2 = Xanadu.Core.Maths.Rect2;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The clips the code reported to the probe (<see cref="ClipProbes"/>) on a shared timeline under
/// the preview: one row each, named after its local, its span drawn as a band
/// shaped by its easing, repeated round its loop, with its keys as diamonds and
/// a staggered clip's later copies fading out after it. It owns the clock the
/// preview's shader reads: it plays round the clips' loop, a press on the ruler
/// scrubs it (and pauses), the button left of the ruler plays and pauses, and a
/// press on a row's name puts the caret on that clip in the code. Presses and
/// drags are read by the shared <see cref="TimelineInputSystem"/>. A preview with run control (<see cref="Run"/>)
/// keeps the clock instead: the timeline follows it, and the button and scrubs pause, play and seek the run.
/// </summary>
internal sealed class ClipTimeline : IDisposable
{
    /// <summary>The beats the lab counts for <c>clock.beats</c> until the editor has a song.</summary>
    public const double LabBpm = 120;

    private const float RulerHeight = 22;
    private const float RowHeight = 18;
    private const float LabelWidth = 120;
    private const float BarWidth = 6;

    /// <summary>Rows it always has room for, and the most it grows to before the rest scroll.</summary>
    public const int MinRows = 6, MaxRows = 12;

    /// <summary>Rows shown at once: one per clip, from <see cref="MinRows"/> up to <see cref="MaxRows"/>; more scroll.</summary>
    public int Rows => Math.Clamp(_clips.Count, MinRows, MaxRows);

    /// <summary>The height the timeline wants.</summary>
    public const float MinHeight = RulerHeight + MinRows * RowHeight + 6;

    /// <summary>The height it wants for the clips it has: every one shown, up to <see cref="MaxRows"/>.</summary>
    public float Height => RulerHeight + Rows * RowHeight + 6;

    private static readonly Color Back = UiRole.Inset;
    private static readonly Color RulerBack = UiRole.Surface;

    private readonly Entity _entity;
    private readonly object _play = new();
    private List<SlangClip> _clips = [];
    private Rect2 _area;
    private int _first;
    private readonly ClipClock _clock = new();

    /// <summary>The default key for each of <see cref="SlangClips.PlayKeys"/>, for the rows.</summary>
    private static readonly string[] KeyLabels = ["S", "D", "K", "L", "F", "Space", "J", "a direction key", "an action key"];

    /// <summary>What a clip on a key or event waits for, said on its row until it first plays.</summary>
    private static string WaitingFor(int pressed) =>
        pressed >= SlangClips.FirstEvent
            ? $"plays on each {SlangClips.EventName(pressed - SlangClips.FirstEvent)} ({PlayStandIns.HowToFake(pressed - SlangClips.FirstEvent)})"
            : $"plays when {KeyLabels[pressed]} is pressed (click the preview first)";

    /// <summary>The canvas item it draws into, its own: cleared and drawn whole each frame.</summary>
    private readonly IRectCanvas _canvas;
    private readonly Handle _item;

    public ClipTimeline(EntityStore entities, IRectCanvas canvas, Handle item)
    {
        (_canvas, _item) = (canvas, item);
        _entity = entities.CreateEntity(new TimelineView(1f), new TimelineFrame());
        _entity.AddSignalHandler<TimelineFrameDue>(_ => Write(ref _entity.GetComponent<TimelineFrame>()));
        _entity.AddSignalHandler<TimelineSeek>(signal => Seek(signal.Event.Ms / 1000));
        _entity.AddSignalHandler<TimelineTogglePlay>(_ => TogglePlay());
        _entity.AddSignalHandler<TimelineGestureStarted>(signal =>
        {
            if (signal.Event.Kind == TimelineGestureKind.Scrub)
                Hold();
        });
        _entity.AddSignalHandler<TimelineGestureEnded>(_ => Released?.Invoke());
        _entity.AddSignalHandler<TimelineRowsScrolled>(signal =>
            _first = Math.Clamp(signal.Event.First, 0, Math.Max(0, _clips.Count - Rows)));
        _entity.AddSignalHandler<TimelineScrubbed>(signal => Scrub(signal.Event.Ms));
        _entity.AddSignalHandler<TimelineLabelPressed>(signal => LabelPressed(signal.Event.Lane));
        _entity.AddSignalHandler<TimelineItemPressed>(signal =>
        {
            if (signal.Event.Item.Ref == _play)
                TogglePlay();
        });
    }

    /// <summary>Whether a press on the ruler moves the shader's clock: false for a preview that keeps its own.</summary>
    public bool Scrubs { get => field || Run is not null; init; } = true;

    /// <summary>The run control of a preview that keeps its own clock: what the play button and scrubs act on.</summary>
    public IPreviewRun? Run { get; set; }

    /// <summary>The IDE's world, when the run is the IDE's game: the play button and scrubs ask it, never the run.</summary>
    public IdeWorld? Requests { get; set; }

    private bool Playing => Run is { } run ? !run.Paused : _clock.Playing;

    private void TogglePlay()
    {
        if (Run is not { } run)
            _clock.Playing = !_clock.Playing;
        else if (Requests is { } requests)
            requests.Send(IdeRequest.Toggle);
        else if (run.Paused)
            run.Play();
        else
            run.Pause();
    }

    private void Hold()
    {
        if (Run is { } run && Requests is { } requests)
            requests.Send(IdeRequest.Hold);
        else if (Run is { } held)
            held.Pause();
        else
            _clock.Playing = false;
    }

    /// <summary>To <paramref name="seconds"/> on the timeline: the run's clock goes to that place in the turn it is in.</summary>
    private void Seek(double seconds)
    {
        if (Run is not null && Requests is { } requests)
            requests.Send(IdeRequest.Seek, (float)(_clock.Lap + seconds));
        else if (Run is { } run)
            run.Seek(_clock.Lap + seconds);
        else
            _clock.Seek(seconds);
    }

    /// <summary>A row's name was pressed: the caret goes to its clip (0-based line and column).</summary>
    public event Action<int, int>? Jump;

    /// <summary>A press on the timeline ended; the code takes its focus back.</summary>
    public event Action? Released;

    /// <summary>The clock the shader reads: seconds and beats.</summary>
    public (float Seconds, float Beats) Clock => _clock.Clock;

    /// <summary>How far round the timeline the clock is, 0..1; 0 when it doesn't go round.</summary>
    public double Progress => _clock.Progress;

    public Rect2 Area { get => _area; set => _area = value; }

    /// <summary>The turn the ruler shows now, in seconds: where it starts and how long it is (0 long with nothing on it).</summary>
    public (double Start, double Length) Shown => _clock.Shown;

    /// <summary>The clips from the code as it is now; the window is worked out again from them.</summary>
    public void Use(List<SlangClip> clips)
    {
        _clips = clips;
        _first = Math.Clamp(_first, 0, Math.Max(0, clips.Count - Rows));
        _clock.Use(clips);
    }

    /// <summary>Moves the clock on while playing; a preview that keeps its own time hands it in instead.</summary>
    public void Advance(float delta, float? ownTime = null) => _clock.Advance(delta, ownTime);

    private Rect2 Ruler => new(_area.Position.X + LabelWidth, _area.Position.Y, _area.Size.X - LabelWidth - BarWidth - 4, RulerHeight);

    private Rect2 PlayButton => new(_area.Position.X + 6, _area.Position.Y + 3, LabelWidth - 12, RulerHeight - 6);

    /// <summary>The turn of the view the playhead is in.</summary>
    private TimelineAxis Axis
    {
        get
        {
            double start = Shown.Start;
            return new TimelineAxis(Ruler, start * 1000, (start + Math.Max(_clock.View, 0.001)) * 1000);
        }
    }

    private TimelineLanes Lanes()
    {
        var body = new Rect2(Ruler.Position.X, _area.Position.Y + RulerHeight + 2, Ruler.Size.X, Rows * RowHeight);
        var labels = new Rect2(_area.Position.X, body.Position.Y, LabelWidth, body.Size.Y);
        var bar = new Rect2(body.End.X + 2, body.Position.Y, BarWidth, body.Size.Y);
        return new TimelineLanes(body, labels, RowHeight, _clips.Count, _first, Rows, bar, bar.Grow(4), 12);
    }

    // The shared timeline

    private double NowMs => _clock.Seconds * 1000;

    private void Write(ref TimelineFrame frame)
    {
        frame.NowMs = NowMs;
        frame.DurationMs = _clock.Window * 1000;
        frame.StepMs = 100;
        frame.StepOriginMs = 0;
        frame.Blocked = false;
        frame.Shown = _area.Size.X > 0;
        frame.Panel = _area;
        frame.Ruler = Ruler;

        frame.Markers.Clear();
        foreach (SlangClip clip in _clips)
        {
            if (!clip.OnKey)
                frame.Markers.Add(clip.Start * ClipBands.Unit(clip) * 1000);
        }

        frame.Scene = Scene();
    }

    private TimelineScene? Scene()
    {
        if (_area.Size.X <= 0)
            return null;

        TimelineAxis axis = Axis;
        var scene = new TimelineScene
        {
            Panel = _area,
            Axis = axis,
            ScrubBand = Scrubs && _clock.Window > 0 ? Ruler : default,
            DurationMs = _clock.Window * 1000,
            SnapScrub = false,
            Lanes = Lanes(),
        };
        if (Scrubs)
        {
            // The play button: a fixed handle left of the ruler.
            Rect2 button = PlayButton;
            scene.Items.Add(TimelineItem.Marker(_play, 0, axis.TimeAt(button.GetCenter().X), area: button) with
            {
                Reach = float.MaxValue,
                Role = TimelineItemRole.Handle,
            });
        }

        return scene;
    }

    /// <summary>Scrubbing stays in the turn shown, so the ruler holds still under the pointer.</summary>
    private void Scrub(double ms)
    {
        TimelineAxis axis = Axis;
        Seek(Math.Clamp(ms, axis.StartMs, axis.EndMs - 1) / 1000);
    }

    private void LabelPressed(int lane)
    {
        if (lane >= 0 && lane < _clips.Count)
            Jump?.Invoke(_clips[lane].Line, _clips[lane].Column);
    }

    // Drawing

    public void Draw()
    {
        IRectCanvas canvas = _canvas;
        Handle item = _item;
        canvas.Clear(item);
        TimelineStack? stack = _entity.TryGetComponent(out TimelineLayer layer) ? layer.Stack : null;
        stack?.Show(false);
        if (_area.Size.X <= 0 || stack is null)
            return;

        var painter = new TimelinePainter(canvas, item, stack);
        TimelineAxis axis = Axis;
        stack.Begin(item, _area, axis);
        painter.Rect(_area, Back);
        Rect2 ruler = Ruler;
        painter.Rect(new Rect2(_area.Position, new Vector2(_area.Size.X, RulerHeight)), RulerBack);

        if (Scrubs)
        {
            Rect2 button = PlayButton;
            painter.Rect(button, Playing ? UiRole.Primary : UiRole.Chosen);
            canvas.DrawTextStyled(item, button, Playing ? "pause" : "play", UiRole.TextBright, 12);
        }
        else
        {
            canvas.DrawTextStyledLeft(item, new Rect2(_area.Position.X + 8, _area.Position.Y, LabelWidth, RulerHeight), "CLIPS", UiRole.TextDim, 12);
        }

        if (_clips.Count == 0)
        {
            canvas.DrawTextStyledLeft(item, new Rect2(ruler.Position.X + 8, _area.Position.Y + RulerHeight + 6, ruler.Size.X, RowHeight),
                "No clips in the code yet. Make one: Clip pop = clock.looped(2).clip(0.2, 0.6);", UiRole.TextMuted, 13);
            stack.Send();
            return;
        }

        List<TimelineTick> ticks = TimelineTicks.Seconds(axis, 56, 10, "s");
        painter.RulerTicks(axis, ruler, ticks, TimelineRulerLook.TwoLevel(
            new TimelineTickLook(10, UiRole.Edge), new TimelineTickLook(4, UiRole.EdgeSubtle)));
        painter.Labels(axis, ruler, ticks, UiRole.TextMuted);

        TimelineLanes lanes = Lanes();
        painter.GridLines(axis, lanes.Body.Position.Y, lanes.Body.End.Y, ticks, UiRole.GridLine);
        for (int lane = lanes.First; lane < Math.Min(_clips.Count, lanes.First + Rows); lane++)
        {
            SlangClip clip = _clips[lane];
            Color colour = UiPaint.Category(lane);
            Rect2 row = lanes.Row(lane);
            row = new Rect2(row.Position.X, row.Position.Y - lanes.ScrollY, row.Size.X, row.Size.Y);
            var label = new Rect2(_area.Position.X + 8, row.Position.Y, LabelWidth - 12, RowHeight);
            canvas.DrawTextMono(item, label, clip.Name, colour, 12, TextAlign.Left);
            if (!clip.OnKey)
            {
                ClipBands.Draw(painter, axis, row, clip, colour, 0);
                continue;
            }

            // A key clip: from the key's last press here, or a note of which key it waits for.
            if (_clock.PressedAt(clip.Pressed) is { } pressed && axis.Shows(pressed * 1000, 1e9))
            {
                painter.Line(pressed * 1000, row.Position.Y, row.End.Y, UiRole.TextBright, 2, clamped: true);
                ClipBands.Draw(painter, axis, row, clip, colour, pressed * 1000);
            }
            else
            {
                canvas.DrawTextStyledLeft(item, new Rect2(row.Position.X + 6, row.Position.Y, row.Size.X, RowHeight),
                    WaitingFor(clip.Pressed), UiRole.TextDim, 12);
            }
        }

        if (lanes.HasBar)
        {
            ScrollSlider slider = lanes.Slider;
            painter.Rect(lanes.Bar, UiRole.Inset);
            painter.Rect(new Rect2(lanes.Bar.Position.X, slider.ThumbStart(lanes.Value), lanes.Bar.Size.X, slider.ThumbLength), UiRole.Edge);
        }

        painter.Playhead(axis, NowMs, ruler.Position.Y + 4, lanes.Body.End.Y, UiRole.TextBright);
        stack.Send();
    }

    public void Dispose()
    {
        if (_entity.IsNull)
            return;
        if (_entity.TryGetComponent(out TimelineLayer layer))
            layer.Stack.Free();
        _entity.DeleteEntity();
    }
}
