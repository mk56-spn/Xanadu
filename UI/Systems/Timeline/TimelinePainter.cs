using System.Collections.Generic;
using Xanadu.Core.Timeline;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Timeline;

/// <summary>How each level of tick is drawn on a ruler: its height up from the ruler's foot, colour and width.</summary>
public readonly record struct TimelineTickLook(float Height, Color Color, float Width = 1f);

/// <summary>A ruler's look per tick level.</summary>
public readonly record struct TimelineRulerLook(
    TimelineTickLook Major,
    TimelineTickLook Half,
    TimelineTickLook Quarter,
    TimelineTickLook Minor)
{
    public TimelineTickLook For(TimelineTickLevel level) => level switch
    {
        TimelineTickLevel.Major => Major,
        TimelineTickLevel.Half => Half,
        TimelineTickLevel.Quarter => Quarter,
        _ => Minor,
    };

    /// <summary>The same look for everything between majors.</summary>
    public static TimelineRulerLook TwoLevel(TimelineTickLook major, TimelineTickLook minor) =>
        new(major, minor, minor, minor);
}

/// <summary>
/// Draws the parts every timeline has, the same way in each tool: the ruler's
/// ticks and labels, lines down through the rows, the playhead, key markers
/// and eased spans. All but the labels are marks on the timeline's GPU stack
/// (<see cref="TimelineStack"/>), in time across, so the stack places them;
/// the labels are text on <paramref name="target"/>. Each tool still draws its
/// own rows, labels and extras around these.
/// </summary>
public readonly struct TimelinePainter(IRectCanvas canvas, Handle target, TimelineStack stack)
{
    /// <summary>The key marker's size, so keys and pins look the same in every timeline.</summary>
    public const float KeyRadius = 6f;

    /// <summary>The playhead's line width and the side of the tab on its top.</summary>
    public const float PlayheadWidth = 2f;
    public const float PlayheadTab = 10f;

    /// <summary>Ticks rising from the foot of <paramref name="ruler"/>.</summary>
    public void RulerTicks(TimelineAxis axis, Rect2 ruler, IReadOnlyList<TimelineTick> ticks, TimelineRulerLook look)
    {
        foreach (TimelineTick tick in ticks)
        {
            TimelineTickLook part = look.For(tick.Level);
            Line(tick.TimeMs, ruler.End.Y - part.Height, ruler.End.Y, part.Color, part.Width, clamped: true);
        }
    }

    /// <summary>The ticks' labels along the top of <paramref name="ruler"/>, just right of each tick; none that would run off its end.</summary>
    public void Labels(TimelineAxis axis, Rect2 ruler, IReadOnlyList<TimelineTick> ticks, Color color, int fontSize = 11)
    {
        foreach (TimelineTick tick in ticks)
        {
            if (tick.Label is not { } label || !axis.Shows(tick.TimeMs))
                continue;

            float x = axis.ClampedX(tick.TimeMs);
            if (x + 28 > ruler.End.X)
                continue;

            canvas.DrawTextStyledLeft(target, new Rect2(x + 3, ruler.Position.Y + 1, 60, 12), label, color, fontSize);
        }
    }

    /// <summary>A line from <paramref name="top"/> to <paramref name="bottom"/> at each tick; minor ones only when given a colour.</summary>
    public void GridLines(
        TimelineAxis axis,
        float top,
        float bottom,
        IReadOnlyList<TimelineTick> ticks,
        Color major,
        Color? minor = null)
    {
        foreach (TimelineTick tick in ticks)
        {
            if (tick.Level != TimelineTickLevel.Major && minor is null)
                continue;
            Line(tick.TimeMs, top, bottom, tick.Level == TimelineTickLevel.Major ? major : minor ?? default, 1, clamped: true);
        }
    }

    /// <summary>The playhead: a line from <paramref name="top"/> to <paramref name="bottom"/>, with a tab on top when <paramref name="tab"/>. Nothing when it is out of the window.</summary>
    public void Playhead(TimelineAxis axis, double ms, float top, float bottom, Color color, bool tab = true) =>
        stack.Add(new TimelineMark(new Vector4((float)ms, (float)ms, top, bottom), TimelineStack.Plain(color),
            new Vector4(tab ? PlayheadTab : 0, 0, 0, 0), TimelineMark.Playhead, 0, 0, PlayheadWidth));

    /// <summary>A line down at a time, from <paramref name="top"/> to <paramref name="bottom"/>; held to the axis's ends when <paramref name="clamped"/>, else gone off them.</summary>
    public void Line(double ms, float top, float bottom, Color color, float width = 1f, bool clamped = false) =>
        stack.Add(new TimelineMark(new Vector4((float)ms, (float)ms, top, bottom), TimelineStack.Plain(color), default,
            TimelineMark.Line, 0, clamped ? TimelineMark.Clamped : 0, width));

    /// <summary>A key marker at a time on a row's middle, shaped by how it eases (a square holds, a diamond is linear, a circle is eased), the selected one larger.</summary>
    public void Key(TimelineAxis axis, Rect2 row, double ms, Color color, EasePreset ease, bool selected) =>
        Key(row, ms, selected ? KeyRadius + 1 : KeyRadius - 1, selected ? Colors.White : color, ease);

    /// <summary>A key marker of <paramref name="radius"/> at a time on a row's middle.</summary>
    public void Key(Rect2 row, double ms, float radius, Color color, EasePreset ease) =>
        stack.Add(new TimelineMark(new Vector4((float)ms, (float)ms, row.Position.Y, row.End.Y), TimelineStack.Plain(color), default,
            ease switch { EasePreset.Step => TimelineMark.KeySquare, EasePreset.Linear => TimelineMark.KeyDiamond, _ => TimelineMark.KeyCircle },
            0, 0, radius));

    /// <summary>
    /// A timed change across a row as a band whose thickness follows its
    /// easing (see <see cref="TimelineEaseBand"/>), cut at the axis's ends.
    /// Where the value runs backwards it takes <paramref name="reverse"/>.
    /// </summary>
    public void Span(TimelineAxis axis, Rect2 row, double fromMs, double toMs, EasePreset? ease, Color color, Color? reverse = null)
    {
        uint kind = ease is null ? TimelineMark.Hairline : ease == EasePreset.Step ? TimelineMark.StepBand : TimelineMark.Band;
        Band(row, fromMs, toMs, kind, ease is { } shaped && kind == TimelineMark.Band ? stack.Curve(shaped) : 0, color, reverse);
    }

    /// <summary>A span whose band follows any curve, such as a cycle that goes out and back.</summary>
    public void Span(TimelineAxis axis, Rect2 row, double fromMs, double toMs, Func<float, float> progress, Color color) =>
        Span(row, fromMs, toMs, Curve(progress), color);

    /// <summary>A curve sampled once for this frame, for many spans that follow it (<see cref="Span(Rect2, double, double, uint, Color)"/>).</summary>
    public uint Curve(Func<float, float> progress) => stack.Curve(progress);

    /// <summary>A span whose band follows a curve already sampled this frame.</summary>
    public void Span(Rect2 row, double fromMs, double toMs, uint curve, Color color) =>
        Band(row, fromMs, toMs, TimelineMark.Band, curve, color, null);

    /// <summary>A flat bar across a row between two times, inset from its top and bottom, cut at the axis's ends.</summary>
    public void Bar(TimelineAxis axis, Rect2 row, double fromMs, double toMs, Color color, float inset = 1f) =>
        stack.Add(new TimelineMark(new Vector4((float)fromMs, (float)toMs, row.Position.Y + inset, row.End.Y - inset),
            TimelineStack.Plain(color), default, TimelineMark.Bar, 0, 0, 0));

    /// <summary>A rect in pixels, filled, or only its edge <paramref name="outline"/> thick.</summary>
    public void Rect(Rect2 area, Color color, float outline = 0f) =>
        stack.Add(new TimelineMark(new Vector4(area.Position.X, area.End.X, area.Position.Y, area.End.Y), TimelineStack.Plain(color), default,
            TimelineMark.Bar, 0, TimelineMark.Pixels | (outline > 0 ? TimelineMark.Outline : 0), outline));

    /// <summary>A rect in pixels shading from <paramref name="top"/> to <paramref name="bottom"/>.</summary>
    public void Gradient(Rect2 area, Color top, Color bottom) =>
        stack.Add(new TimelineMark(new Vector4(area.Position.X, area.End.X, area.Position.Y, area.End.Y), TimelineStack.Plain(top),
            TimelineStack.Plain(bottom), TimelineMark.Gradient, 0, TimelineMark.Pixels, 0));

    /// <summary>
    /// A rect between two times (cut at the axis's ends), <paramref name="left"/> and <paramref name="right"/> pixels
    /// added to its ends: a flag beside a time is <c>TimeRect(t, t, …, 1, 9)</c>.
    /// </summary>
    public void TimeRect(double fromMs, double toMs, float top, float bottom, Color color, float left = 0f, float right = 0f, float outline = 0f) =>
        stack.Add(new TimelineMark(new Vector4((float)fromMs, (float)toMs, top, bottom), TimelineStack.Plain(color), new Vector4(left, right, 0, 0),
            TimelineMark.Bar, 0, outline > 0 ? TimelineMark.Outline : 0, outline));

    /// <summary>
    /// A bar between two times at least <paramref name="minWidth"/> pixels wide (widened about its middle), cut at the
    /// axis's ends; with <paramref name="grip"/>, only that many pixels at its start (<paramref name="end"/> false) or end.
    /// </summary>
    public void Held(double fromMs, double toMs, float top, float bottom, Color color, float minWidth, float grip = 0f, bool end = false) =>
        stack.Add(new TimelineMark(new Vector4((float)fromMs, (float)toMs, top, bottom), TimelineStack.Plain(color), new Vector4(0, 0, minWidth, 0),
            TimelineMark.Bar, 0, grip <= 0 ? 0 : end ? TimelineMark.EdgeEnd : TimelineMark.EdgeStart, grip));

    /// <summary>A disc at a time (<paramref name="shift"/> pixels across from it), centred <paramref name="y"/> down, or a ring <paramref name="ring"/> thick.</summary>
    public void Circle(double ms, float y, float radius, Color color, float ring = 0f, float shift = 0f) =>
        stack.Add(new TimelineMark(new Vector4((float)ms, (float)ms, y, y), TimelineStack.Plain(color), new Vector4(ring, shift, 0, 0),
            TimelineMark.KeyCircle, 0, ring > 0 ? TimelineMark.Outline : 0, radius));

    /// <summary>A diamond at a time, centred <paramref name="y"/> down, its corners <paramref name="radius"/> out.</summary>
    public void Diamond(double ms, float y, float radius, Color color) =>
        stack.Add(new TimelineMark(new Vector4((float)ms, (float)ms, y, y), TimelineStack.Plain(color), default, TimelineMark.KeyDiamond, 0, 0, radius));

    /// <summary>A filled polygon, its corners in pixels from an anchor at a time (or at <paramref name="ms"/> pixels when <paramref name="pixels"/>) and <paramref name="y"/> down.</summary>
    public void Polygon(double ms, float y, ReadOnlySpan<Vector2> corners, Color color, bool pixels = false)
    {
        if (corners.Length < 3)
            return;
        stack.Add(new TimelineMark(new Vector4((float)ms, 0, y, corners.Length), TimelineStack.Plain(color), default,
            TimelineMark.Polygon, stack.Points(corners), pixels ? TimelineMark.Pixels : 0, 0));
    }

    /// <summary>The time under a pixel across, for parts a tool still places by pixel (text).</summary>
    public double TimeAt(float x) => stack.Axis.TimeAt(x);

    private void Band(Rect2 row, double fromMs, double toMs, uint kind, uint curve, Color color, Color? reverse) =>
        stack.Add(new TimelineMark(new Vector4((float)fromMs, (float)toMs, row.Position.Y, row.End.Y), TimelineStack.Plain(color),
            TimelineStack.Plain(reverse ?? color), kind, curve, 0, 0));
}
