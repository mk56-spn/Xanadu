namespace Xanadu.Model.Playfields;

/// <summary>
/// The taiko-style bar along the top of the play view: every note coming
/// scrolls in from the right and crosses the mark near the left on its time,
/// so the timing of what's next reads at a glance. Screen pixels, design space.
/// </summary>
public static class TimingBar
{
    /// <summary>How far in from the view's left and right edges the bar sits.</summary>
    public const float Inset = 32f;

    /// <summary>How far down from the view's top: under the HUD's top strip, above its judgements list.</summary>
    public const float Top = 96f;

    public const float Height = 80f;

    /// <summary>How far in from the bar's left end the mark notes are hit on is.</summary>
    public const float MarkX = 150f;

    /// <summary>How far ahead the bar shows, from the mark to its right end, ms.</summary>
    public const double LookaheadMs = 2000;

    /// <summary>How long a note stays on past the mark, ms, before it leaves the bar.</summary>
    public const double PastMs = 250;

    /// <summary>A tap's radius; a dash is bigger, like taiko's big notes.</summary>
    public const float TapRadius = 20f;

    public const float DashRadius = 28f;

    /// <summary>The bar from an orb's head to its tail, as tall as this.</summary>
    public const float HoldHeight = 22f;

    /// <summary>The bar's box inside the part of the view that shows.</summary>
    public static Rect2 Box(Rect2 visible) =>
        new(visible.Position.X + Inset, visible.Position.Y + Top, visible.Size.X - Inset * 2f, Height);

    /// <summary>Where a note at <paramref name="timeMs"/> is along the bar at <paramref name="nowMs"/>, screen x.</summary>
    public static float X(Rect2 box, double timeMs, double nowMs) =>
        box.Position.X + MarkX + (float)((timeMs - nowMs) / LookaheadMs) * (box.Size.X - MarkX);
}
