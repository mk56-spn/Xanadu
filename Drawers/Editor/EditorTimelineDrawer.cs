using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core.Keys;
using Xanadu.Core.Theme;
using Xanadu.Core.Timeline;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Editor;
using Xanadu.Model.Levels;
using Xanadu.Model.Playfields;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Timeline;

namespace Xanadu.Drawers.Editor;

/// <summary>
/// The editor's timeline: a shaded panel with its beat bands and bar numbers,
/// the song's waveform, the BPM and start markers, the tick grid, every note as
/// a dot in its colour (a dash as a bar, an entrance as a diamond, an orb as a
/// gold span to its tail) and the playhead, a line with a head and a glow.
/// </summary>
public sealed class EditorTimelineDrawer(EditorDrawSurface surface)
{
    // Softened so the grid guides the eye without outshouting the notes on it.
    public static readonly Color MainSnapColor = Palette.WithAlpha(Colors.White, 0.6f);
    public static readonly Color HalfSnapColor = Palette.WithAlpha(Palette.Danger, 0.55f);
    public static readonly Color QuarterSnapColor = Palette.WithAlpha(Palette.PrimarySoft, 0.55f);

    private const float MarkerTagHeight = 18f;
    private const float MarkerTagPadding = 6f;
    private const float MarkerTagGap = 3f;

    /// <summary>A rough advance for bold caption text; the canvas cannot measure.</summary>
    private const float MarkerTagCharWidth = 7.5f;

    private static readonly Color MarkerTagBackground = Palette.WithAlpha(Palette.SurfaceDeep, 0.94f);

    private readonly EditorDrawSurface _surface = surface;
    private readonly EditorWaveformDrawer _waveform = new EditorWaveformDrawer(surface);

    /// <summary>This frame's painter, onto the editor timeline's GPU stack (<see cref="TimelineStack"/>).</summary>
    private TimelinePainter _painter;

    public void Draw(EditorFrame frame)
    {
        PlayfieldView view = frame.View;
        Playhead playhead = frame.Playhead;
        TimelineView timeline = frame.Timeline;
        Rect2 ruler = EditorLayout.RulerRect(view);
        TimelineStack? stack = frame.Entity.TryGetComponent(out TimelineLayer layer) ? layer.Stack : null;
        stack?.Show(false);
        if (stack is null)
            return;
        (long windowStart, long windowEnd) = EditorLayout.TimelineWindow(playhead, timeline);
        TimelineAxis axis = Axis(ruler, windowStart, windowEnd);
        stack.Begin(_surface.Target, ruler, axis);
        _painter = new TimelinePainter(_surface.Canvas, _surface.Target, stack);
        _painter.Rect(ruler, Palette.SurfaceDeep);
        // A shade along the top, so the panel reads as sunk into the footer.
        _painter.Gradient(new Rect2(ruler.Position, new Vector2(ruler.Size.X, ruler.Size.Y * 0.35f)),
            new Color(0f, 0f, 0f, 0.35f), new Color(0f, 0f, 0f, 0f));
        _painter.Rect(ruler, PlayfieldColors.BorderColor, 1);

        if (playhead.DurationMs <= 0)
        {
            stack.Send();
            _surface.Canvas.DrawText(
                _surface.Target,
                ruler,
                "Load a song to enable the timeline",
                PlayfieldColors.DimTextColor);
            return;
        }

        DrawBeatBands(ruler, playhead, windowStart, windowEnd);
        _waveform.Draw(ruler, frame.Preview, windowStart, windowEnd);
        DrawBarNumbers(ruler, playhead, windowStart, windowEnd);
        DrawBpmMarker(ruler, playhead, windowStart, windowEnd);
        TimelinePainter painter = _painter;
        painter.RulerTicks(axis, ruler, TempoTimelineTicks.For(axis, playhead.Tempo), RulerLook);

        foreach ((Entity entity, Rect2 bounds) in EditorTimelineNotes.Slots(
                     _surface.Entities, ruler, windowStart, windowEnd, timeline.Zoom))
            DrawNoteSlot(entity.GetComponent<Note>(), bounds, frame.Selection.Contains(entity));

        long shownMs = Math.Clamp((long)Math.Round(playhead.ShownMs), windowStart, windowEnd);
        DrawGroupKeys(view, playhead, axis, windowStart, windowEnd, shownMs);
        DrawPlayhead(painter, axis, ruler, shownMs);
        stack.Send();
    }

    /// <summary>
    /// The picked group's strip above the notes: its name, a diamond at every
    /// beat one of its keys plays on (a looping group's repeats dimmer), and
    /// the playhead through it. Nothing while no group is picked.
    /// </summary>
    private void DrawGroupKeys(PlayfieldView view, Playhead playhead, TimelineAxis axis, long windowStart, long windowEnd, long shownMs)
    {
        GroupDocument? group = null;
        string? node = null;
        foreach (Entity level in _surface.Entities.Query<LevelGroups, EditorGroupEdit>().Entities)
            (group, node) = EditorGroupTarget.Of(level);
        if (group is null)
            return;

        IRectCanvas canvas = _surface.Canvas;
        Handle target = _surface.Target;
        Rect2 strip = EditorLayout.GroupKeysRect(view);
        _painter.Rect(strip, Palette.SurfaceInset);
        _painter.Rect(strip, Palette.WithAlpha(Palette.Gold, 0.35f), 1);

        float middle = strip.GetCenter().Y;
        double nowBeat = playhead.Tempo.BeatAt(shownMs);

        // Keys a member holds of its own (the escape hatch) show small and dim
        // under the group's, so they are never invisible; they are edited in one-member mode.
        if (node is "" && group.HasMemberKeys)
        {
            foreach (string member in group.Members)
            {
                foreach ((_, double beat) in GroupKeys.Shown(group, playhead.Tempo, windowStart, windowEnd, member))
                {
                    _painter.Circle(Math.Round(playhead.Tempo.TimeAt(beat)), strip.End.Y - 5f, 2.5f, Palette.WithAlpha(Palette.Warning, 0.7f));
                }
            }
        }

        foreach ((float clipTime, double beat) in node is null ? [] : GroupKeys.Shown(group, playhead.Tempo, windowStart, windowEnd, node))
        {
            double ms = Math.Round(playhead.Tempo.TimeAt(beat));
            // The loop's first pass is the keys as written; later passes are repeats.
            bool written = Math.Abs(beat - clipTime) < 0.0001;
            bool here = Math.Abs(beat - nowBeat) < 0.02;
            Color colour = here ? Palette.GoldLight : written ? Palette.Gold : Palette.WithAlpha(Palette.Gold, 0.5f);
            const float r = 6f;
            _painter.Diamond(ms, middle, r + 1.5f, new Color(0f, 0f, 0f, 0.6f));
            _painter.Diamond(ms, middle, r, colour);
        }

        // The name sits left of the strip, over the clock, where it covers no key.
        string label = node switch
        {
            null => "SELECT ONE MEMBER",
            "" => group.Name.ToUpperInvariant(),
            _ => $"{node.ToUpperInvariant()} ONLY",
        };
        if (group.Clip.Loop)
            label += $" · LOOP {group.Clip.LoopEnd - group.Clip.LoopStart:0.##}";
        var tag = new Rect2(EditorLayout.Margin, strip.Position.Y, strip.Position.X - EditorLayout.Margin * 2, strip.Size.Y);
        canvas.DrawTextWeighted(target, tag, label, node is "" ? Palette.Gold : Palette.Warning, UiType.Caption, TextAlign.Right, bold: true);

        _painter.Line(shownMs, strip.Position.Y, strip.End.Y, Colors.White, clamped: true);
        if (node is not null)
            DrawGroupFieldRows(view, playhead, group, node, windowStart, windowEnd, shownMs, nowBeat);
    }

    /// <summary>
    /// One row per field the picked group (or the one member) keys, over the
    /// footer's top edge: the field's name on the left, a small diamond per key
    /// of that field alone (a loop's repeats dimmer), and the playhead through them.
    /// </summary>
    private void DrawGroupFieldRows(
        PlayfieldView view, Playhead playhead, GroupDocument group, string node,
        long windowStart, long windowEnd, long shownMs, double nowBeat)
    {
        List<KeyField> fields = GroupKeys.FieldRows(group, node);
        if (fields.Count == 0)
            return;

        IRectCanvas canvas = _surface.Canvas;
        Handle target = _surface.Target;
        Color accent = node is "" ? Palette.Gold : Palette.Warning;
        Rect2 panel = EditorLayout.GroupFieldPanelRect(view, fields.Count);
        _painter.Rect(panel, Palette.WithAlpha(Palette.Surface, 0.92f));
        _painter.Rect(panel, Palette.WithAlpha(accent, 0.3f), 1);
        for (int row = 0; row < fields.Count; row++)
        {
            Rect2 lane = EditorLayout.GroupFieldRowRect(view, row);
            _painter.Rect(lane, Palette.SurfaceInset);
            var tag = new Rect2(EditorLayout.Margin + 6, lane.Position.Y, lane.Position.X - EditorLayout.Margin - 14, lane.Size.Y);
            canvas.DrawTextWeighted(target, tag, fields[row].Shown.ToUpperInvariant(), Palette.WithAlpha(accent, 0.85f),
                UiType.Caption, TextAlign.Right, bold: false);

            float middle = lane.GetCenter().Y;
            foreach ((float clipTime, double beat) in GroupKeys.Shown(group, playhead.Tempo, windowStart, windowEnd, node, fields[row].Name))
            {
                double ms = Math.Round(playhead.Tempo.TimeAt(beat));
                bool written = Math.Abs(beat - clipTime) < 0.0001;
                bool here = Math.Abs(beat - nowBeat) < 0.02;
                Color colour = here ? Palette.GoldLight : written ? accent : Palette.WithAlpha(accent, 0.5f);
                const float r = 4.5f;
                _painter.Diamond(ms, middle, r + 1.5f, new Color(0f, 0f, 0f, 0.6f));
                _painter.Diamond(ms, middle, r, colour);
            }
            _painter.Line(shownMs, lane.Position.Y, lane.End.Y, Colors.White, clamped: true);
        }
    }

    /// <summary>
    /// A note on the timeline, in its colour on a dark rim: a dot for a tap, a
    /// bar for a dash, a diamond for the entrance, and for an orb a dot with a
    /// gold span reaching to its tail. A selected one gets the selection ring.
    /// </summary>
    private void DrawNoteSlot(in Note note, Rect2 bounds, bool selected)
    {
        double ms = note.TimeMs;
        Vector2 centre = bounds.GetCenter();
        float radius = bounds.Size.X / 2f;
        Color colour = PlayfieldColors.ColorFor(note);
        Color rim = new(0f, 0f, 0f, 0.55f);

        if (note.IsOrb && note.EndMs > note.TimeMs)
        {
            _painter.TimeRect(ms, note.EndMs, centre.Y - radius * 0.45f, centre.Y + radius * 0.45f, Palette.WithAlpha(colour, 0.45f));
            _painter.Circle(note.EndMs, centre.Y, radius * 0.6f, colour);
        }

        if (note.IsEntrance)
        {
            float r = radius * 1.25f;
            _painter.Diamond(ms, centre.Y, r + 1.5f, rim);
            _painter.Diamond(ms, centre.Y, r, new Color(0.75f, 0.88f, 1f));
        }
        else if (note.IsDash)
        {
            float across = radius * 1.6f, half = radius * 0.45f;
            _painter.TimeRect(ms, ms, centre.Y - half - 1.5f, centre.Y + half + 1.5f, rim, -across - 1.5f, across + 1.5f);
            _painter.TimeRect(ms, ms, centre.Y - half, centre.Y + half, colour, -across, across);
        }
        else
        {
            _painter.Circle(ms, centre.Y, radius + 1.5f, rim);
            _painter.Circle(ms, centre.Y, radius, colour);
            _painter.Circle(ms, centre.Y - radius * 0.3f, radius * 0.35f, new Color(1f, 1f, 1f, 0.35f), shift: -radius * 0.25f);
        }

        if (selected)
            _painter.Circle(ms, centre.Y, radius + 4f, PlayfieldColors.SelectedNoteColor, ring: 1.5f);
    }

    /// <summary>The playhead: a soft glow, the line, and a head at the top.</summary>
    private void DrawPlayhead(TimelinePainter painter, TimelineAxis axis, Rect2 ruler, long timeMs)
    {
        painter.TimeRect(timeMs, timeMs, ruler.Position.Y, ruler.End.Y, new Color(1f, 1f, 1f, 0.08f), -4f, 4f);
        painter.Playhead(axis, timeMs, ruler.Position.Y, ruler.End.Y, Colors.White);
        painter.Polygon(timeMs, ruler.Position.Y, [new Vector2(-6f, 0), new Vector2(6f, 0), new Vector2(0, 7f)], Colors.White);
    }

    /// <summary>
    /// The bar number at the top of each bar line, counted from the song's
    /// start by the tempo map, so a change of metre keeps the count right.
    /// Only drawn when bars are wide enough to read them.
    /// </summary>
    private void DrawBarNumbers(Rect2 ruler, Playhead playhead, long windowStart, long windowEnd)
    {
        TempoMap tempo = playhead.Tempo;
        TimelineAxis axis = Axis(ruler, windowStart, windowEnd);
        int bar = 0;
        float lastX = float.NegativeInfinity;
        foreach (TempoTick tick in tempo.Ticks(tempo.TimeAt(0), windowEnd, 1))
        {
            if (!tick.OnBar)
                continue;
            bar++;
            if (tick.TimeMs < windowStart)
                continue;

            float x = axis.ClampedX((long)tick.TimeMs);
            if (x - lastX < 28f)
                continue;
            lastX = x;
            _painter.Line(tick.TimeMs, ruler.Position.Y + 1f, ruler.End.Y - 1f, new Color(1f, 1f, 1f, 0.12f), clamped: true);
            _surface.Canvas.DrawTextWeighted(_surface.Target, new Rect2(x + 3f, ruler.Position.Y + 2f, 40f, 14f), bar.ToString(),
                Palette.WithAlpha(Palette.TextMuted, 0.8f), UiType.Caption, TextAlign.Left, bold: false);
        }
    }

    /// <summary>The ruler's snap ticks: beats tallest, then halves, quarters and the finer lines.</summary>
    private static readonly TimelineRulerLook RulerLook = new(
        new(16f, MainSnapColor, 2f),
        new(11f, HalfSnapColor, 2f),
        new(7f, QuarterSnapColor),
        new(4f, PlayfieldColors.GridColor));

    private static TimelineAxis Axis(Rect2 ruler, long windowStart, long windowEnd) =>
        new(ruler, windowStart, windowEnd);

    /// <summary>A faint band per beat, brighter on the first beat of each bar (bars from the tempo map).</summary>
    private void DrawBeatBands(Rect2 ruler, Playhead playhead, long windowStart, long windowEnd)
    {
        TempoMap tempo = playhead.Tempo;
        double firstBeat = Math.Floor(tempo.BeatAt(windowStart));
        foreach (TempoTick tick in tempo.Ticks(tempo.TimeAt(firstBeat), windowEnd, 1))
        {
            double start = tick.TimeMs;
            double end = tempo.TimeAt(tick.Beat + 1);
            if (end < windowStart || start > windowEnd)
                continue;

            // A pixel's gap before the next beat's band.
            _painter.TimeRect(start, end, ruler.Position.Y + 1, ruler.End.Y - 1, new Color(1f, 1f, 1f, tick.OnBar ? 0.028f : 0.012f), 0f, -1f);
        }
    }

    /// <summary>
    /// A marker at the offset and at every BPM change, tagged with the tempo
    /// (and the bar length when it isn't four). Read-only here: songs are
    /// timed on the song timing screen.
    /// </summary>
    private void DrawBpmMarker(Rect2 ruler, Playhead playhead, long windowStart, long windowEnd)
    {
        foreach (TempoPoint point in playhead.Tempo.Points)
        {
            if (point.TimeMs < windowStart || point.TimeMs > windowEnd)
                continue;

            float x = Axis(ruler, windowStart, windowEnd).ClampedX((long)Math.Round(point.TimeMs));
            _painter.TimeRect(point.TimeMs, point.TimeMs, ruler.Position.Y, ruler.End.Y, PlayfieldColors.SelectedNoteColor, 0f, 2f);

            string label = point.BeatsPerBar == 4
                ? $"{TempoText.Bpm(point.Bpm)} BPM"
                : $"{TempoText.Bpm(point.Bpm)} BPM {point.BeatsPerBar}/4";
            DrawMarkerTag(ruler, x + 2, label, PlayfieldColors.SelectedNoteColor, rightOfLine: true);
        }
    }

    /// <summary>
    /// A horizontal tag at the top of the ruler beside a marker line, on a
    /// solid backing so the waveform and ticks never show through its text.
    /// </summary>
    private void DrawMarkerTag(Rect2 ruler, float lineX, string label, Color color, bool rightOfLine)
    {
        float width = label.Length * MarkerTagCharWidth + MarkerTagPadding * 2;
        float left = rightOfLine ? lineX + MarkerTagGap : lineX - MarkerTagGap - width;
        left = Math.Clamp(left, ruler.Position.X + 2, ruler.End.X - width - 2);

        var tag = new Rect2(left, ruler.Position.Y + 3, width, MarkerTagHeight);
        _surface.Canvas.DrawRect(_surface.Target, tag, MarkerTagBackground);
        _surface.Canvas.DrawBorder(_surface.Target, tag, Palette.WithAlpha(color, 0.55f), 1);
        _surface.Canvas.DrawTextWeighted(
            _surface.Target,
            tag,
            label,
            color,
            UiType.Caption,
            TextAlign.Center,
            bold: true);
    }
}
