using Friflo.Engine.ECS;
using Xanadu.Core.Theme;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>The size a text is drawn at, in design pixels; on a text editor, its zoom.</summary>
public struct TextSize(int value) : IComponent
{
    public int Value = value;
}

/// <summary>
/// The view maths of a text editor, kept apart from its drawing so it can be tested on its own: the code's zoom steps,
/// keeping a column in view sideways, and the overview ruler's strip (the whole text squeezed into the editor's
/// height, a mark per line worth finding).
/// </summary>
public static class TextEditorView
{
    /// <summary>The code's sizes from smallest to largest, from the type scale: zooming steps through them.</summary>
    public static readonly int[] Sizes = [UiType.Caption, UiType.Small, UiType.Body, UiType.Label, UiType.Section, UiType.Heading];

    /// <summary>The size a text editor starts at, and the one Ctrl+0 gives back.</summary>
    public const int DefaultSize = UiType.Small;

    /// <summary>Columns kept clear between the caret and the edge it scrolls towards.</summary>
    public const int SideMargin = 4;

    /// <summary>The overview ruler's width, at the editor's right edge.</summary>
    public const float RulerWidth = UiMetrics.Space.Md;

    /// <summary>The smallest height a ruler mark is drawn at, so one line in a long text still shows.</summary>
    public const float MarkHeight = UiMetrics.Border.Thick;

    /// <summary><paramref name="steps"/> sizes on from <paramref name="size"/> (one not on the scale starts from the nearest), held to the scale.</summary>
    public static int Zoom(int size, int steps)
    {
        int nearest = 0;
        for (int i = 1; i < Sizes.Length; i++)
        {
            if (Math.Abs(Sizes[i] - size) < Math.Abs(Sizes[nearest] - size))
                nearest = i;
        }

        return Sizes[Math.Clamp(nearest + steps, 0, Sizes.Length - 1)];
    }

    /// <summary>
    /// The first column to show so <paramref name="column"/> is in view with <see cref="SideMargin"/> to spare on the
    /// side it scrolls towards: unchanged while it already is, scrolled just enough when it isn't.
    /// </summary>
    public static int KeepInView(int first, int column, int visible)
    {
        int margin = Math.Min(SideMargin, Math.Max(0, (visible - 1) / 2));
        if (column - margin < first)
            return Math.Max(0, column - margin);
        if (column + margin >= first + visible)
            return Math.Max(0, column + margin - visible + 1);
        return first;
    }

    /// <summary>How far sideways a text scrolls: its longest line just fits, with a margin after it.</summary>
    public static int MostFirstColumn(int longest, int visible) => Math.Max(0, longest + SideMargin - visible);

    /// <summary>The ruler's strip in an editor's area: its whole height at the right edge.</summary>
    public static Rect2 Ruler(Rect2 area) => new(area.End.X - RulerWidth, area.Position.Y, RulerWidth, area.Size.Y);

    /// <summary>Where a line's mark starts on the ruler: the whole text spread over the strip's height.</summary>
    public static float RulerY(Rect2 strip, int line, int lines) => strip.Position.Y + strip.Size.Y * line / Math.Max(1, lines);

    /// <summary>The height <paramref name="count"/> lines take on the ruler, never under <see cref="MarkHeight"/>.</summary>
    public static float RulerHeight(Rect2 strip, int count, int lines) => MathF.Max(MarkHeight, strip.Size.Y * count / Math.Max(1, lines));

    /// <summary>The line at a height on the ruler.</summary>
    public static int RulerLine(Rect2 strip, float y, int lines)
    {
        float along = Math.Clamp((y - strip.Position.Y) / Math.Max(1, strip.Size.Y), 0, 1);
        return Math.Clamp((int)(along * lines), 0, Math.Max(0, lines - 1));
    }
}
