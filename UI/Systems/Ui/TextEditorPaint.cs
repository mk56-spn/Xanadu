using System.Collections.Generic;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Canvas;
using static Xanadu.Ui.Ecs.Ui.TextEditorLayout;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// What <see cref="TextEditorDrawSystem"/> paints along one row of the text, at the editor's zoom and scrolled with it
/// sideways: the selection, a find's matches, the text in its runs' colours, inlays and colour swatches, and a marked
/// word's underline.
/// </summary>
internal sealed class TextEditorPaint(IRectCanvas canvas)
{
    /// <summary>An inlay's text against the code's, and a colour swatch's side against a line: 11 and 10 at the default size.</summary>
    private const float InlayScale = 11f / TextEditorView.DefaultSize, SwatchScale = 0.5f;

    /// <summary>From one dot of a dotted underline to the next.</summary>
    private const float DotStep = 4;

    // The code theme's colours, resolved on the GPU (UiCodeColours).
    private static readonly Color Background = UiCodeRole.Background;
    private static readonly Color Plain = UiCodeRole.Plain;
    private static readonly Color InlayText = UiCodeRole.Inlay;
    private static readonly Color InlayPill = UiCodeRole.InlayPill;
    private static readonly Color SelectionFill = UiCodeRole.Selection;
    private static readonly Color SwatchRing = UiCodeRole.SwatchRing;
    private static readonly Color MatchFill = UiCodeRole.Match;
    private static readonly Color CurrentMatch = UiCodeRole.CurrentMatch;

    /// <summary>A find's matches on one line, behind the text; the selected one brighter.</summary>
    public void DrawMatches(Handle item, TextEditorLayout layout, TextSearch search, int index, int selected, List<TextInlay> inlays, float y)
    {
        IReadOnlyList<TextMatch> matches = search.Matches;
        for (int i = search.FirstOn(index); i < matches.Count && matches[i].Line == index; i++)
        {
            float from = layout.TextLeft + VisualColumn(inlays, matches[i].Column) * layout.CharWidth;
            float to = layout.TextLeft + VisualColumn(inlays, matches[i].Column + matches[i].Length) * layout.CharWidth;
            canvas.DrawRect(item, new Rect2(from, y + 1, to - from, layout.LineHeight - 2), i == selected ? CurrentMatch : MatchFill);
        }
    }

    /// <summary>The selected part of one line; a line the selection runs past shows one more column for its line break.</summary>
    public void DrawSelection(Handle item, TextEditorLayout layout, TextBuffer buffer,
        ((int Line, int Column) Start, (int Line, int Column) End) selection, int index, List<TextInlay> inlays, float y)
    {
        var (start, end) = selection;
        if (index < start.Line || index > end.Line)
            return;

        int from = index == start.Line ? start.Column : 0;
        int to = index == end.Line ? end.Column : buffer.Lines[index].Length;
        float x0 = layout.TextLeft + VisualColumn(inlays, from) * layout.CharWidth;
        // The end stops before an inlay sitting right at it, so the inlay isn't taken into the selection.
        int visualEnd = to;
        foreach (TextInlay inlay in inlays)
        {
            if (inlay.Column < to)
                visualEnd += inlay.Label.Length + 1;
        }

        float x1 = layout.TextLeft + visualEnd * layout.CharWidth + (index < end.Line ? layout.CharWidth : 0);
        if (x1 > x0)
            canvas.DrawRect(item, new Rect2(x0, y, x1 - x0, layout.LineHeight), SelectionFill);
    }

    public void DrawLine(Handle item, TextEditorLayout layout, string line, TextLineDecor decor, float y)
    {
        int visual = 0, logical = 0;
        foreach (TextInlay inlay in decor.Inlays)
        {
            DrawText(item, layout, line, decor.Runs, logical, inlay.Column, visual, y);
            visual += inlay.Column - logical;
            logical = inlay.Column;
            if (inlay.Swatch is { } swatch)
                DrawSwatch(item, layout, swatch, visual, y);
            else
                DrawInlay(item, layout, inlay.Label, visual, y);
            visual += inlay.Label.Length + 1;
        }

        DrawText(item, layout, line, decor.Runs, logical, line.Length, visual, y);
    }

    /// <summary>An inlay in a smaller face on a faint pill, so it can't be read as text.</summary>
    public void DrawInlay(Handle item, TextEditorLayout layout, string label, int visualColumn, float y)
    {
        float charWidth = layout.CharWidth;
        // The inlay has label + 1 columns of room; its smaller text sits centred in a pill a little narrower.
        float room = (label.Length + 1) * charWidth;
        int inlaySize = (int)MathF.Round(layout.FontSize * InlayScale);
        float textWidth = label.Length * charWidth * inlaySize / layout.FontSize;
        float pill = textWidth + 8;
        float x = layout.TextLeft + visualColumn * charWidth + (room - pill) / 2 - charWidth / 2;
        canvas.DrawRect(item, new Rect2(x, y + 3, pill, layout.LineHeight - 6), InlayPill);
        canvas.DrawTextMono(item, new Rect2(x + 4 - TextPadding, y, textWidth + TextPadding * 2 + 8, layout.LineHeight), label, InlayText, inlaySize, TextAlign.Left);
    }

    /// <summary>A colour square in its one column, ringed so a dark or see-through colour still shows; alpha shows as the background through it.</summary>
    public void DrawSwatch(Handle item, TextEditorLayout layout, Color colour, int visualColumn, float y)
    {
        float size = MathF.Round(layout.LineHeight * SwatchScale);
        float x = layout.TextLeft + visualColumn * layout.CharWidth + (layout.CharWidth - size) / 2;
        float top = y + (layout.LineHeight - size) / 2;
        canvas.DrawRect(item, new Rect2(x, top, size, size), SwatchRing);
        canvas.DrawRect(item, new Rect2(x + 1, top + 1, size - 2, size - 2), Background);
        canvas.DrawRect(item, new Rect2(x + 1, top + 1, size - 2, size - 2), colour);
    }

    /// <summary>Columns [from, to) of a line, each run in its colour and the rest plain, starting at a visual column.</summary>
    public void DrawText(Handle item, TextEditorLayout layout, string line, List<TextRun> runs, int from, int to, int visual, float y)
    {
        int at = from;
        foreach (TextRun run in runs)
        {
            int start = Math.Max(run.Start, from), end = Math.Min(run.End, to);
            if (end <= start)
                continue;
            if (start > at)
                DrawAt(item, layout, line[at..start], visual + at - from, y, Plain);
            DrawAt(item, layout, line[start..end], visual + start - from, y, run.Colour);
            at = end;
        }

        if (to > at)
            DrawAt(item, layout, line[at..to], visual + at - from, y, Plain);
    }

    public void DrawAt(Handle item, TextEditorLayout layout, string text, int visualColumn, float y, Color colour)
    {
        if (text.Trim().Length == 0)
            return;
        float x = layout.TextLeft + visualColumn * layout.CharWidth - TextPadding;
        canvas.DrawTextMono(item, new Rect2(x, y, text.Length * layout.CharWidth + TextPadding * 2 + 8, layout.LineHeight), text, colour, layout.FontSize, TextAlign.Left);
    }

    /// <summary>The word at a mark's column underlined, solid or in dots.</summary>
    public void Underline(Handle item, TextEditorLayout layout, string line, List<TextInlay> inlays, TextLineMark mark, float y)
    {
        int start = Math.Clamp(mark.Underline, 0, line.Length);
        int end = start;
        while (end < line.Length && (char.IsLetterOrDigit(line[end]) || line[end] == '_'))
            end++;
        end = Math.Max(end, start + 1);
        float x0 = layout.TextLeft + VisualColumn(inlays, start) * layout.CharWidth;
        float width = (end - start) * layout.CharWidth;
        if (!mark.Dotted)
        {
            canvas.DrawRect(item, new Rect2(x0, y + layout.LineHeight - 3, width, 2), mark.Colour);
            return;
        }

        for (float x = x0; x < x0 + width; x += DotStep)
            canvas.DrawRect(item, new Rect2(x, y + layout.LineHeight - 3, Math.Min(2, x0 + width - x), 2), mark.Colour);
    }
}
