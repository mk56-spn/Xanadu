using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// The overview ruler down a text editor's right edge, which is also its scroll track: the whole text squeezed into
/// the editor's height (<see cref="TextEditorView"/>), the rows shown as a window on it, a mark in the owner's colour
/// for each line the owner marks (a problem: its <see cref="TextLineMark.Colour"/>, the same mark the line is drawn
/// with), a find's matches and the caret's line. A press or drag on it scrolls there (<c>TextEditorInputSystem</c>).
/// </summary>
internal sealed class TextEditorRuler(IRectCanvas canvas)
{
    private static readonly Color Background = UiCodeRole.Background;
    private static readonly Color Edge = UiRole.EdgeSubtle;
    private static readonly Color Window = UiCodeRole.IndentGuide;
    private static readonly Color MatchMark = UiCodeRole.CurrentMatch;
    private static readonly Color CaretMark = UiRole.Accent;

    /// <summary>Each editor's marked lines and what they were found from: they are looked for again only when that moves.</summary>
    private readonly ConditionalWeakTable<TextEditorLayout, Marks> _marks = [];

    public void Draw(Handle item, in TextEditor editor)
    {
        TextEditorLayout layout = editor.Layout;
        TextBuffer buffer = editor.Buffer;
        int lines = buffer.Lines.Count;
        Rect2 strip = TextEditorView.Ruler(layout.Area);
        canvas.DrawRect(item, strip, Background);
        canvas.DrawRect(item, new Rect2(strip.Position.X, strip.Position.Y, UiMetrics.Border.Thin, strip.Size.Y), Edge);

        if (layout.Rows.Count > 0)
        {
            int first = layout.Rows[0].Line, last = layout.Rows[^1].Line;
            float top = TextEditorView.RulerY(strip, first, lines);
            canvas.DrawRect(item, new Rect2(strip.Position.X + 1, top, strip.Size.X - 1, TextEditorView.RulerHeight(strip, last - first + 1, lines)), Window);
        }

        // Matches down the middle, problems over them at full width, the caret's line over all.
        float inset = MathF.Round(strip.Size.X / 4);
        if (editor.Search is { } search)
        {
            int drawn = -1;
            foreach (TextMatch match in search.Matches)
            {
                if (match.Line == drawn)
                    continue;
                drawn = match.Line;
                Mark(item, strip, drawn, lines, inset, MatchMark);
            }
        }

        foreach ((int line, Color colour) in MarkedLines(editor))
            Mark(item, strip, line, lines, UiMetrics.Border.Medium, colour);
        Mark(item, strip, buffer.Line, lines, 0, CaretMark, UiMetrics.Border.Medium);
    }

    private void Mark(Handle item, Rect2 strip, int line, int lines, float inset, Color colour, float height = TextEditorView.MarkHeight)
    {
        float y = MathF.Min(TextEditorView.RulerY(strip, line, lines), strip.End.Y - height);
        canvas.DrawRect(item, new Rect2(strip.Position.X + inset, y, strip.Size.X - inset * 2, MathF.Max(height, TextEditorView.RulerHeight(strip, 1, lines))), colour);
    }

    /// <summary>
    /// The lines the owner marks, from the same decoration it draws them with. Asking for every line is work, so it is
    /// done again only when the text shown, its length or the owner's version moved (a compile's problems).
    /// </summary>
    private List<(int Line, Color Colour)> MarkedLines(in TextEditor editor)
    {
        TextEditorLayout layout = editor.Layout;
        TextBuffer buffer = editor.Buffer;
        Marks marks = _marks.GetOrCreateValue(layout);
        if (marks.Buffer == buffer && marks.OwnerVersion == editor.OwnerVersion && marks.Count == buffer.Lines.Count)
            return marks.Lines;

        (marks.Buffer, marks.OwnerVersion, marks.Count) = (buffer, editor.OwnerVersion, buffer.Lines.Count);
        marks.Lines.Clear();
        for (int line = 0; line < buffer.Lines.Count; line++)
        {
            if (layout.Decorate(buffer, line).Mark is { Dotted: false } mark)
                marks.Lines.Add((line, mark.Colour));
        }

        return marks.Lines;
    }

    private sealed class Marks
    {
        public TextBuffer? Buffer;
        public int OwnerVersion, Count;
        public readonly List<(int Line, Color Colour)> Lines = [];
    }
}
