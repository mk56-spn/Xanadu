using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Canvas;
using static Xanadu.Ui.Ecs.Ui.TextEditorLayout;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// Draws every <see cref="TextEditor"/> in the monospaced face: line numbers,
/// the caret's line, the selection behind the text, the caret, and what the
/// owner adds (the signals in <c>TextEditorSignals.cs</c>): coloured runs, inlays as small
/// pills, boxed cells, and marked lines (tinted, a word underlined, a note on a
/// row of its own under the line, so it is never cut off by a long line), and
/// a faint guide down each indent step (blank lines carry the guides of the
/// code around them). A block that folds (<see cref="TextFolds"/>) has a chevron in the gutter; folded, its lines
/// are skipped and its header ends in a pill showing the closing line, pressed to open it again.
/// Redrawn whole when anything it shows moved; only the visible rows are drawn.
/// An editor on a laid-out node takes this frame's box first (<see cref="TextEditors.Follow"/>):
/// drawing runs after layout, so the text never trails its node.
/// </summary>
public sealed class TextEditorDrawSystem(IRectCanvas canvas) : QuerySystem<TextEditor>
{
    private const int InlaySize = 11;

    /// <summary>From one dot of a dotted underline to the next.</summary>
    private const float DotStep = 4;

    // The code theme's colours, resolved on the GPU (UiCodeColours).
    private static readonly Color Background = UiCodeRole.Background;
    private static readonly Color GutterText = UiCodeRole.Gutter;
    private static readonly Color Plain = UiCodeRole.Plain;
    private static readonly Color BoxFill = UiCodeRole.Box;
    private static readonly Color InlayText = UiCodeRole.Inlay;
    private static readonly Color InlayPill = UiCodeRole.InlayPill;
    private static readonly Color CaretLine = UiCodeRole.CaretLine;
    private static readonly Color SelectionFill = UiCodeRole.Selection;
    private static readonly Color SwatchRing = UiCodeRole.SwatchRing;
    private static readonly Color IndentGuide = UiCodeRole.IndentGuide;
    private static readonly Color StrayIndent = UiCodeRole.StrayIndent;
    private static readonly Color OpenChevron = UiCodeRole.OpenChevron;
    private static readonly Color MatchFill = UiCodeRole.Match;
    private static readonly Color CurrentMatch = UiCodeRole.CurrentMatch;

    private readonly List<TextCell> _boxed = [];
    private readonly List<TextSpan> _lit = [];

    protected override void OnUpdate() => Query.EachEntity(new DrawEditors(this, Query.Store));

    private void Draw(ref TextEditor editor, bool focused)
    {
        TextBuffer buffer = editor.Buffer;
        TextEditorLayout layout = editor.Layout;
        Handle item = editor.Item;

        // Solid while typing or moving, blinking once still; hidden without focus.
        bool caretOn = focused && (editor.SinceCaretMove < 0.5f || (int)(editor.SinceCaretMove * 2) % 2 == 0);

        // Nothing the caret is on stays hidden, and the first line shown is one that shows.
        TextFolds folds = layout.Folds(buffer);
        folds.Show(buffer.Line);
        if (folds.Hiding(layout.Scroll) is var hiding and >= 0)
            layout.Scroll = hiding;
        if (layout.Drawn is not { } before || before.Buffer != buffer || before.Line != buffer.Line || before.Column != buffer.Column)
            StickyHeaders.KeepCaretClear(layout, buffer, folds);

        // The picture stays on the canvas until cleared: redraw only when something it shows moved.
        layout.Editor.EmitSignal(new TextVersionDue());
        TextSearch? search = editor.Search;
        search?.Update(buffer);
        var drawn = new TextEditorDrawn(buffer, buffer.Version, buffer.Line, buffer.Column, buffer.Anchor, layout.Scroll, layout.Area,
            focused, caretOn, editor.OwnerVersion, item, folds.Version, search?.Version ?? -1, editor.Carets.Version);
        if (layout.Drawn == drawn)
            return;

        layout.Drawn = drawn;
        canvas.Clear(item);
        canvas.DrawRect(item, layout.Area, Background);
        layout.Rows.Clear();
        layout.Pills.Clear();
        layout.CaretRect = null;
        _boxed.Clear();
        _lit.Clear();
        layout.Editor.EmitSignal(new TextPrepare(buffer, _boxed, _lit));

        int selectedMatch = search?.Selected(buffer) ?? -1;
        float charWidth = layout.CharWidth;
        float bottom = layout.Area.End.Y - Inset;
        float y = layout.Area.Position.Y + Inset;
        for (int index = layout.Scroll; index < buffer.Lines.Count && y + LineHeight <= bottom; index = folds.Next(index))
        {
            string line = buffer.Lines[index];
            TextLineDecor decor = layout.Decorate(buffer, index);
            var row = new Rect2(layout.Area.Position.X, y, layout.Area.Size.X, LineHeight);

            // A tint is a plain colour (alpha above 0) or a theme role (alpha below 0, UiPaint); 0 is none.
            if (decor.Mark is { Tint.A: not 0f } tinted)
                canvas.DrawRect(item, row, tinted.Tint);
            else if (index == buffer.Line && focused)
                canvas.DrawRect(item, row, CaretLine);

            if (buffer.HasSelection)
                DrawSelection(item, layout, buffer, buffer.Selection, index, decor.Inlays, y);
            IReadOnlyList<TextCaret> extra = editor.Carets.Any(buffer) ? editor.Carets.Extra : [];
            foreach (TextCaret caret in extra)
            {
                if (caret.HasSelection)
                    DrawSelection(item, layout, buffer, caret.Selection, index, decor.Inlays, y);
            }

            int guides = GuideLevel(buffer, index);
            for (int step = 0; step < guides; step++)
                canvas.DrawRect(item, new Rect2(layout.TextLeft + VisualColumn(decor.Inlays, step * TextBuffer.Indent) * charWidth, y, 1, LineHeight), IndentGuide);
            // Off the steps: the stray part of the indent marked, clicked to put the text where it belongs.
            if (TextIndent.Misaligned(line))
            {
                float from = layout.TextLeft + VisualColumn(decor.Inlays, guides * TextBuffer.Indent) * charWidth;
                float to = layout.TextLeft + VisualColumn(decor.Inlays, TextIndent.Of(line)) * charWidth;
                canvas.DrawRect(item, new Rect2(from, y + 1, to - from, LineHeight - 2), StrayIndent);
                canvas.DrawRect(item, new Rect2(from, y, 1, LineHeight), UiRole.Warn);
            }

            canvas.DrawTextMono(
                item, new Rect2(layout.Area.Position.X, y, Gutter - TextPadding, LineHeight), (index + 1).ToString(),
                index == buffer.Line ? Plain : GutterText, FontSize, TextAlign.Right);
            foreach (TextSpan span in _lit)
            {
                if (span.Line != index)
                    continue;
                float from = layout.TextLeft + VisualColumn(decor.Inlays, span.Column) * charWidth;
                canvas.DrawRect(item, new Rect2(from, y + 1, span.Length * charWidth, LineHeight - 2), span.Fill);
            }

            if (search is not null)
                DrawMatches(item, layout, search, index, selectedMatch, decor.Inlays, y);

            foreach (TextCell cell in _boxed)
            {
                if (cell.Line == index)
                    canvas.DrawRect(item, new Rect2(layout.TextLeft + VisualColumn(decor.Inlays, cell.Column) * charWidth, y + 1, charWidth, LineHeight - 2), BoxFill);
            }

            DrawLine(item, layout, line, decor, y);
            if (decor.RightNote is var (rightText, rightColour))
            {
                float textEnd = layout.TextLeft + (VisualColumn(decor.Inlays, line.Length) + 2) * charWidth;
                float noteWidth = rightText.Length * charWidth;
                float rightEdge = layout.Area.End.X - Inset;
                float x = MathF.Max(textEnd, rightEdge - noteWidth);
                if (x + noteWidth <= layout.Area.End.X)
                    canvas.DrawTextMono(item, new Rect2(x, y, noteWidth + charWidth, LineHeight), rightText, rightColour, FontSize, TextAlign.Left);
            }
            if (folds.CanFold(index))
                DrawFold(item, layout, buffer, folds, index, VisualColumn(decor.Inlays, line.Length), y);
            foreach (TextCaret caret in extra)
            {
                if (caret.Line == index && caretOn)
                    canvas.DrawRect(item, new Rect2(layout.TextLeft + VisualColumn(decor.Inlays, caret.Column) * charWidth - 1, y + 2, 2, LineHeight - 4), UiRole.Accent);
            }

            if (index == buffer.Line)
            {
                float x = layout.TextLeft + VisualColumn(decor.Inlays, buffer.Column) * charWidth;
                layout.CaretRect = new Rect2(x - 1, y, 2, LineHeight);
                if (caretOn)
                    canvas.DrawRect(item, new Rect2(x - 1, y + 2, 2, LineHeight - 4), UiRole.Accent);
            }

            layout.Rows.Add((y, index, null));
            y += LineHeight;

            if (decor.Mark is { } mark)
            {
                if (mark.Underline >= 0)
                    Underline(item, layout, line, decor.Inlays, mark, y - LineHeight);
                if (mark.Note is { } note && y + LineHeight <= bottom)
                {
                    int indent = line.Length - line.TrimStart(' ').Length;
                    canvas.DrawRect(item, new Rect2(layout.Area.Position.X, y, layout.Area.Size.X, LineHeight), mark.Tint);
                    DrawAt(item, layout, "└ " + note, indent, y, mark.Colour);
                    layout.Rows.Add((y, index, Math.Max(0, mark.Underline)));
                    y += LineHeight;
                }
            }
        }

        DrawSticky(item, layout, buffer, folds);
    }

    /// <summary>
    /// Sticky scroll: the headers of the blocks the top line sits in (a function, then the block inside it), pinned over
    /// the top rows, so where the code shown belongs stays in sight. Drawing only: presses go to the rows under them.
    /// </summary>
    private void DrawSticky(Handle item, TextEditorLayout layout, TextBuffer buffer, TextFolds folds)
    {
        IReadOnlyList<int> headers = StickyHeaders.Over(layout.Scroll, folds);
        int count = headers.Count;
        if (count == 0)
            return;
        float top = layout.Area.Position.Y, y = top + Inset;
        canvas.DrawRect(item, new Rect2(layout.Area.Position.X, top, layout.Area.Size.X, Inset + count * LineHeight), Background);
        for (int k = 0; k < count; k++, y += LineHeight)
        {
            int header = headers[k];
            canvas.DrawTextMono(item, new Rect2(layout.Area.Position.X, y, Gutter - TextPadding, LineHeight), (header + 1).ToString(), GutterText, FontSize, TextAlign.Right);
            DrawLine(item, layout, buffer.Lines[header], layout.Decorate(buffer, header), y);
        }

        canvas.DrawRect(item, new Rect2(layout.Area.Position.X, y, layout.Area.Size.X, 1), IndentGuide);
    }

    /// <summary>A chevron in the gutter, down while open; folded, right, and the closing line in a pill after the text.</summary>
    private void DrawFold(Handle item, TextEditorLayout layout, TextBuffer buffer, TextFolds folds, int index, int end, float y)
    {
        const float Half = 3.5f;
        var centre = new Vector2(layout.Area.Position.X + Gutter + 1, y + LineHeight / 2);
        bool folded = folds.IsFolded(index);
        ReadOnlySpan<Vector2> chevron = folded
            ? [centre + new Vector2(-Half / 2, -Half), centre + new Vector2(Half, 0), centre + new Vector2(-Half / 2, Half)]
            : [centre + new Vector2(-Half, -Half / 2), centre + new Vector2(Half, -Half / 2), centre + new Vector2(0, Half)];
        canvas.DrawPolygon(item, chevron, folded ? Plain : OpenChevron);
        if (!folded)
            return;

        // The brace the header opens is hidden with the block when it stands on the next line: the pill shows it.
        string closing = buffer.Lines[folds.EndOf(index)].Trim();
        string label = (buffer.Lines[index].TrimEnd().EndsWith('{') ? "… " : "{ … ") + closing;
        float charWidth = layout.CharWidth, x = layout.TextLeft + (end + 1) * charWidth;
        var pill = new Rect2(x - charWidth / 2, y + 2, (label.Length + 1) * charWidth, LineHeight - 4);
        canvas.DrawRect(item, pill, InlayPill);
        DrawAt(item, layout, label, end + 1, y, InlayText);
        layout.Pills.Add((pill, index));
    }

    /// <summary>A find's matches on one line, behind the text; the selected one brighter.</summary>
    private void DrawMatches(Handle item, TextEditorLayout layout, TextSearch search, int index, int selected, List<TextInlay> inlays, float y)
    {
        IReadOnlyList<TextMatch> matches = search.Matches;
        for (int i = search.FirstOn(index); i < matches.Count && matches[i].Line == index; i++)
        {
            float from = layout.TextLeft + VisualColumn(inlays, matches[i].Column) * layout.CharWidth;
            float to = layout.TextLeft + VisualColumn(inlays, matches[i].Column + matches[i].Length) * layout.CharWidth;
            canvas.DrawRect(item, new Rect2(from, y + 1, to - from, LineHeight - 2), i == selected ? CurrentMatch : MatchFill);
        }
    }

    /// <summary>
    /// How many indent guides a line shows: its whole indent steps, so the text
    /// itself is never crossed. A blank line takes the shallower of the nearest
    /// non-blank lines above and below, so guides run through gaps in a block.
    /// </summary>
    private static int GuideLevel(TextBuffer buffer, int index)
    {
        int own = Indent(buffer.Lines[index]);
        if (own >= 0)
            return own / TextBuffer.Indent;

        int above = -1, below = -1;
        for (int i = index - 1; i >= 0 && above < 0; i--)
            above = Indent(buffer.Lines[i]);
        for (int i = index + 1; i < buffer.Lines.Count && below < 0; i++)
            below = Indent(buffer.Lines[i]);
        return Math.Max(0, Math.Min(above, below)) / TextBuffer.Indent;
    }

    /// <summary>Leading spaces of a line, or -1 for a blank one.</summary>
    private static int Indent(string line)
    {
        int spaces = 0;
        while (spaces < line.Length && line[spaces] == ' ')
            spaces++;
        return spaces == line.Length ? -1 : spaces;
    }

    /// <summary>The selected part of one line; a line the selection runs past shows one more column for its line break.</summary>
    private void DrawSelection(Handle item, TextEditorLayout layout, TextBuffer buffer,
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
            canvas.DrawRect(item, new Rect2(x0, y, x1 - x0, LineHeight), SelectionFill);
    }

    private void DrawLine(Handle item, TextEditorLayout layout, string line, TextLineDecor decor, float y)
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
    private void DrawInlay(Handle item, TextEditorLayout layout, string label, int visualColumn, float y)
    {
        float charWidth = layout.CharWidth;
        // The inlay has label + 1 columns of room; its smaller text sits centred in a pill a little narrower.
        float room = (label.Length + 1) * charWidth;
        float textWidth = label.Length * charWidth * InlaySize / FontSize;
        float pill = textWidth + 8;
        float x = layout.TextLeft + visualColumn * charWidth + (room - pill) / 2 - charWidth / 2;
        canvas.DrawRect(item, new Rect2(x, y + 3, pill, LineHeight - 6), InlayPill);
        canvas.DrawTextMono(item, new Rect2(x + 4 - TextPadding, y, textWidth + TextPadding * 2 + 8, LineHeight), label, InlayText, InlaySize, TextAlign.Left);
    }

    /// <summary>A colour square in its one column, ringed so a dark or see-through colour still shows; alpha shows as the background through it.</summary>
    private void DrawSwatch(Handle item, TextEditorLayout layout, Color colour, int visualColumn, float y)
    {
        const float Size = 10;
        float x = layout.TextLeft + visualColumn * layout.CharWidth + (layout.CharWidth - Size) / 2;
        float top = y + (LineHeight - Size) / 2;
        canvas.DrawRect(item, new Rect2(x, top, Size, Size), SwatchRing);
        canvas.DrawRect(item, new Rect2(x + 1, top + 1, Size - 2, Size - 2), Background);
        canvas.DrawRect(item, new Rect2(x + 1, top + 1, Size - 2, Size - 2), colour);
    }

    /// <summary>Columns [from, to) of a line, each run in its colour and the rest plain, starting at a visual column.</summary>
    private void DrawText(Handle item, TextEditorLayout layout, string line, List<TextRun> runs, int from, int to, int visual, float y)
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

    private void DrawAt(Handle item, TextEditorLayout layout, string text, int visualColumn, float y, Color colour)
    {
        if (text.Trim().Length == 0)
            return;
        float x = layout.TextLeft + visualColumn * layout.CharWidth - TextPadding;
        canvas.DrawTextMono(item, new Rect2(x, y, text.Length * layout.CharWidth + TextPadding * 2 + 8, LineHeight), text, colour, FontSize, TextAlign.Left);
    }

    /// <summary>The word at a mark's column underlined, solid or in dots.</summary>
    private void Underline(Handle item, TextEditorLayout layout, string line, List<TextInlay> inlays, TextLineMark mark, float y)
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
            canvas.DrawRect(item, new Rect2(x0, y + LineHeight - 3, width, 2), mark.Colour);
            return;
        }

        for (float x = x0; x < x0 + width; x += DotStep)
            canvas.DrawRect(item, new Rect2(x, y + LineHeight - 3, Math.Min(2, x0 + width - x), 2), mark.Colour);
    }

    private readonly struct DrawEditors(TextEditorDrawSystem System, EntityStore Store) : IEachEntity<TextEditor>
    {
        public void Execute(ref TextEditor editor, int id)
        {
            Entity entity = Store.GetEntityById(id);
            TextEditors.Follow(entity, ref editor);
            System.Draw(ref editor, entity.Tags.Has<TextEditorFocused>());
        }
    }
}
