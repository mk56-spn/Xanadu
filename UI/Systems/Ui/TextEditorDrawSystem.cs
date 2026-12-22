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
/// The text scrolls sideways under a gutter that stays put, its size follows the editor's zoom (<see cref="TextSize"/>),
/// and an overview ruler down the right edge (<see cref="TextEditorRuler"/>) marks the whole text and is its scroll track.
/// Redrawn whole when anything it shows moved; only the visible rows are drawn.
/// An editor on a laid-out node takes this frame's box first (<see cref="TextEditors.Follow"/>):
/// drawing runs after layout, so the text never trails its node.
/// </summary>
public sealed class TextEditorDrawSystem(IRectCanvas canvas) : QuerySystem<TextEditor>
{
    // The code theme's colours, resolved on the GPU (UiCodeColours).
    private static readonly Color Background = UiCodeRole.Background;
    private static readonly Color GutterText = UiCodeRole.Gutter;
    private static readonly Color Plain = UiCodeRole.Plain;
    private static readonly Color BoxFill = UiCodeRole.Box;
    private static readonly Color InlayText = UiCodeRole.Inlay;
    private static readonly Color InlayPill = UiCodeRole.InlayPill;
    private static readonly Color CaretLine = UiCodeRole.CaretLine;
    private static readonly Color IndentGuide = UiCodeRole.IndentGuide;
    private static readonly Color StrayIndent = UiCodeRole.StrayIndent;
    private static readonly Color OpenChevron = UiCodeRole.OpenChevron;

    private readonly TextEditorPaint _paint = new(canvas);
    private readonly TextEditorRuler _ruler = new(canvas);
    private readonly List<TextCell> _boxed = [];
    private readonly List<TextSpan> _lit = [];
    private readonly List<TextBand> _bands = [];

    /// <summary>Each row's fill behind the gutter, painted again once the text is drawn so text scrolled under it is hidden.</summary>
    private readonly List<(float Y, Color? Fill, int Line, bool Note)> _gutter = [];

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
        // However the caret moved (a key, a click, the owner going somewhere), it stays clear of the sticky headers and in view
        // sideways; a new size or zoom works the sideways scroll out afresh from the caret.
        bool resized = layout.Drawn is not { } was || was.Area != layout.Area || was.FontSize != layout.FontSize;
        if (resized)
            layout.FirstColumn = 0;
        bool caretMoved = layout.Drawn is not { } before || before.Buffer != buffer || before.Line != buffer.Line || before.Column != buffer.Column;
        if (caretMoved)
            StickyHeaders.KeepCaretClear(layout, buffer, folds);
        if (caretMoved || resized)
            layout.RevealColumn(buffer, buffer.Line, buffer.Column);

        // The picture stays on the canvas until cleared: redraw only when something it shows moved.
        layout.Editor.EmitSignal(new TextVersionDue());
        TextSearch? search = editor.Search;
        search?.Update(buffer);
        var drawn = new TextEditorDrawn(buffer, buffer.Version, buffer.Line, buffer.Column, buffer.Anchor, layout.Scroll, layout.FirstColumn,
            layout.FontSize, layout.Area, focused, caretOn, editor.OwnerVersion, item, folds.Version, search?.Version ?? -1, editor.Carets.Version, editor.Over);
        if (layout.Drawn == drawn)
            return;

        layout.Drawn = drawn;
        // Its Spine world draws it, from the cells TextEditorCells makes.
        if (editor.World is not null)
            return;
        canvas.Clear(item);
        canvas.DrawRect(item, layout.Area, Background);
        layout.Rows.Clear();
        layout.Pills.Clear();
        layout.CaretRect = null;
        _boxed.Clear();
        _lit.Clear();
        _bands.Clear();
        _gutter.Clear();
        layout.Editor.EmitSignal(new TextPrepare(buffer, _boxed, _lit, _bands));
        if (editor.Over.Flash is { } flash)
            _lit.Add(flash);

        int selectedMatch = search?.Selected(buffer) ?? -1;
        float charWidth = layout.CharWidth, lineHeight = layout.LineHeight;
        float bottom = layout.Area.End.Y - Inset;
        float y = layout.Area.Position.Y + Inset;
        for (int index = layout.Scroll; index < buffer.Lines.Count && y + lineHeight <= bottom; index = folds.Next(index))
        {
            string line = buffer.Lines[index];
            TextLineDecor decor = layout.Decorate(buffer, index);
            var row = new Rect2(layout.Area.Position.X, y, layout.Area.Size.X, lineHeight);
            bool hasNote = decor.Mark is { Note: not null } && y + lineHeight * 2 <= bottom;
            DrawBands(item, layout, folds, index, y, hasNote ? lineHeight * 2 : lineHeight);

            // A tint is a plain colour (alpha above 0) or a theme role (alpha below 0, UiPaint); 0 is none.
            Color? fill = decor.Mark is { Tint.A: not 0f } tinted ? tinted.Tint : index == buffer.Line && focused ? CaretLine : null;
            if (fill is { } rowFill)
                canvas.DrawRect(item, row, rowFill);
            _gutter.Add((y, fill, index, false));

            if (buffer.HasSelection)
                _paint.DrawSelection(item, layout, buffer, buffer.Selection, index, decor.Inlays, y);
            IReadOnlyList<TextCaret> extra = editor.Carets.Any(buffer) ? editor.Carets.Extra : [];
            foreach (TextCaret caret in extra)
            {
                if (caret.HasSelection)
                    _paint.DrawSelection(item, layout, buffer, caret.Selection, index, decor.Inlays, y);
            }

            int guides = GuideLevel(buffer, index);
            for (int step = 0; step < guides; step++)
                canvas.DrawRect(item, new Rect2(layout.TextLeft + VisualColumn(decor.Inlays, step * TextBuffer.Indent) * charWidth, y, 1, lineHeight), IndentGuide);
            // Off the steps: the stray part of the indent marked, clicked to put the text where it belongs.
            if (TextIndent.Misaligned(line))
            {
                float from = layout.TextLeft + VisualColumn(decor.Inlays, guides * TextBuffer.Indent) * charWidth;
                float to = layout.TextLeft + VisualColumn(decor.Inlays, TextIndent.Of(line)) * charWidth;
                canvas.DrawRect(item, new Rect2(from, y + 1, to - from, lineHeight - 2), StrayIndent);
                canvas.DrawRect(item, new Rect2(from, y, 1, lineHeight), UiRole.Warn);
            }

            foreach (TextSpan span in _lit)
            {
                if (span.Line != index)
                    continue;
                float from = layout.TextLeft + VisualColumn(decor.Inlays, span.Column) * charWidth;
                canvas.DrawRect(item, new Rect2(from, y + 1, span.Length * charWidth, lineHeight - 2), span.Fill);
            }

            if (search is not null)
                _paint.DrawMatches(item, layout, search, index, selectedMatch, decor.Inlays, y);

            foreach (TextCell cell in _boxed)
            {
                if (cell.Line == index)
                    canvas.DrawRect(item, new Rect2(layout.TextLeft + VisualColumn(decor.Inlays, cell.Column) * charWidth, y + 1, charWidth, lineHeight - 2), BoxFill);
            }

            _paint.DrawLine(item, layout, line, decor, y);
            if (editor.Over.Link is { } link && link.Line == index)
                _paint.Underline(item, layout, line, decor.Inlays, new TextLineMark(default, link.Fill, link.Column), y);
            if (decor.RightNote is var (rightText, rightColour))
            {
                float textEnd = layout.TextLeft + (VisualColumn(decor.Inlays, line.Length) + 2) * charWidth;
                float noteWidth = rightText.Length * charWidth;
                float rightEdge = layout.TextRight - Inset;
                float x = MathF.Max(textEnd, rightEdge - noteWidth);
                if (x + noteWidth <= layout.TextRight)
                    canvas.DrawTextMono(item, new Rect2(x, y, noteWidth + charWidth, lineHeight), rightText, rightColour, layout.FontSize, TextAlign.Left);
            }
            if (folds.IsFolded(index))
                DrawPill(item, layout, buffer, folds, index, VisualColumn(decor.Inlays, line.Length), y);
            foreach (TextCaret caret in extra)
            {
                if (caret.Line == index && caretOn)
                    canvas.DrawRect(item, new Rect2(layout.TextLeft + VisualColumn(decor.Inlays, caret.Column) * charWidth - 1, y + 2, 2, lineHeight - 4), UiRole.Accent);
            }

            if (index == buffer.Line)
            {
                float x = layout.TextLeft + VisualColumn(decor.Inlays, buffer.Column) * charWidth;
                layout.CaretRect = new Rect2(x - 1, y, 2, lineHeight);
                if (caretOn)
                    canvas.DrawRect(item, new Rect2(x - 1, y + 2, 2, lineHeight - 4), UiRole.Accent);
            }

            layout.Rows.Add((y, index, null));
            y += lineHeight;

            if (decor.Mark is { } mark)
            {
                if (mark.Underline >= 0)
                    _paint.Underline(item, layout, line, decor.Inlays, mark, y - lineHeight);
                if (mark.Note is { } note && y + lineHeight <= bottom)
                {
                    int indent = line.Length - line.TrimStart(' ').Length;
                    canvas.DrawRect(item, new Rect2(layout.Area.Position.X, y, layout.Area.Size.X, lineHeight), mark.Tint);
                    _paint.DrawAt(item, layout, "└ " + note, indent, y, mark.Colour);
                    layout.Rows.Add((y, index, Math.Max(0, mark.Underline)));
                    _gutter.Add((y, mark.Tint, index, true));
                    y += lineHeight;
                }
            }
        }

        DrawGutter(item, layout, buffer, folds);
        DrawSticky(item, layout, buffer, folds);
        _ruler.Draw(item, editor);
    }

    /// <summary>Multi-line faint boxes behind semantic blocks (e.g. systems, fragment functions) for one visible row.</summary>
    private void DrawBands(Handle item, TextEditorLayout layout, TextFolds folds, int index, float y, float height)
    {
        if (_bands.Count == 0)
            return;
        float baseLeft = layout.TextEdge, baseRight = layout.TextRight - 4;
        foreach (TextBand band in _bands)
        {
            if (index < band.FirstLine || index > band.LastLine)
                continue;
            float left = baseLeft + band.Inset, width = baseRight - left - band.Inset;
            if (width <= 4)
                continue;
            bool top = index == band.FirstLine;
            bool bottom = index == band.LastLine || (folds.IsFolded(index) && folds.EndOf(index) >= band.LastLine);
            Color border = UiPaint.Faded(band.Edge, 0.45f);
            canvas.DrawRect(item, new Rect2(left, y, width, height), band.Fill);
            canvas.DrawRect(item, new Rect2(left, y, 2, height), band.Edge);
            canvas.DrawRect(item, new Rect2(left + width - 1, y, 1, height), border);
            if (top)
                canvas.DrawRect(item, new Rect2(left, y, width, 1), border);
            if (bottom)
                canvas.DrawRect(item, new Rect2(left, y + height - 1, width, 1), border);
        }
    }

    /// <summary>
    /// The gutter over each row, painted after the text so text scrolled sideways is hidden under it: the row's fill,
    /// the line's number and, for a block that folds, its chevron.
    /// </summary>
    private void DrawGutter(Handle item, TextEditorLayout layout, TextBuffer buffer, TextFolds folds)
    {
        float left = layout.Area.Position.X, width = layout.TextEdge - left;
        foreach ((float y, Color? fill, int line, bool note) in _gutter)
        {
            var room = new Rect2(left, y, width, layout.LineHeight);
            canvas.DrawRect(item, room, Background);
            if (fill is { } rowFill)
                canvas.DrawRect(item, room, rowFill);
            if (note)
                continue;
            canvas.DrawTextMono(item, new Rect2(left, y, layout.Gutter - TextPadding, layout.LineHeight), (line + 1).ToString(),
                line == buffer.Line ? Plain : GutterText, layout.FontSize, TextAlign.Right);
            if (folds.CanFold(line))
                DrawChevron(item, layout, folds.IsFolded(line), y);
        }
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
        float left = layout.Area.Position.X, top = layout.Area.Position.Y, y = top + Inset, lineHeight = layout.LineHeight;
        canvas.DrawRect(item, new Rect2(left, top, layout.Area.Size.X, Inset + count * lineHeight), Background);
        for (int k = 0; k < count; k++)
            _paint.DrawLine(item, layout, buffer.Lines[headers[k]], layout.Decorate(buffer, headers[k]), y + k * lineHeight);
        canvas.DrawRect(item, new Rect2(left, top, layout.TextEdge - left, Inset + count * lineHeight), Background);
        for (int k = 0; k < count; k++, y += lineHeight)
            canvas.DrawTextMono(item, new Rect2(left, y, layout.Gutter - TextPadding, lineHeight), (headers[k] + 1).ToString(), GutterText, layout.FontSize, TextAlign.Right);

        canvas.DrawRect(item, new Rect2(left, y, layout.Area.Size.X, 1), IndentGuide);
    }

    /// <summary>A chevron in the gutter: down while open, right while folded.</summary>
    private void DrawChevron(Handle item, TextEditorLayout layout, bool folded, float y)
    {
        float half = layout.LineHeight * ChevronScale;
        var centre = new Vector2(layout.Area.Position.X + layout.Gutter + 1, y + layout.LineHeight / 2);
        ReadOnlySpan<Vector2> chevron = folded
            ? [centre + new Vector2(-half / 2, -half), centre + new Vector2(half, 0), centre + new Vector2(-half / 2, half)]
            : [centre + new Vector2(-half, -half / 2), centre + new Vector2(half, -half / 2), centre + new Vector2(0, half)];
        canvas.DrawPolygon(item, chevron, folded ? Plain : OpenChevron);
    }

    /// <summary>A chevron's half size against a line's height: 3.5 at the default size.</summary>
    private const float ChevronScale = 3.5f / 20f;

    /// <summary>What a folded block hides (<see cref="TextFolds.Hidden"/>) in a pill after its header's text.</summary>
    private void DrawPill(Handle item, TextEditorLayout layout, TextBuffer buffer, TextFolds folds, int index, int end, float y)
    {
        string label = folds.Hidden(buffer, index);
        float charWidth = layout.CharWidth, x = layout.TextLeft + (end + 1) * charWidth;
        var pill = new Rect2(x - charWidth / 2, y + 2, (label.Length + 1) * charWidth, layout.LineHeight - 4);
        canvas.DrawRect(item, pill, InlayPill);
        _paint.DrawAt(item, layout, label, end + 1, y, InlayText);
        layout.Pills.Add((pill, index));
    }

    /// <summary>
    /// How many indent guides a line shows: its whole indent steps, so the text
    /// itself is never crossed. A blank line takes the shallower of the nearest
    /// non-blank lines above and below, so guides run through gaps in a block.
    /// </summary>
    internal static int GuideLevel(TextBuffer buffer, int index)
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
