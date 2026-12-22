using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Friflo.Engine.ECS;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// Where a text editor's text sits on screen: its area, the first line shown,
/// the rows drawn last frame (a line, or the note under a marked line) and the
/// blocks folded away in each text it has shown (<see cref="TextFolds"/>).
/// Turns points into places in the text and back.
/// </summary>
public sealed class TextEditorLayout
{
    public const float Inset = 10;

    /// <summary>A line's height and the gutter's width per pixel of the font: 20 and 44 at the default 14.</summary>
    private const float LineSpacing = 20f / TextEditorView.DefaultSize, GutterSpacing = 44f / TextEditorView.DefaultSize;

    /// <summary>The canvas's text sits this far right of its box's left edge.</summary>
    public const float TextPadding = 4;

    private readonly TextLineDecor _scratch = new();

    /// <summary>Each text's folds, kept with the text: an editor showing several in turn (tabs) keeps each one's.</summary>
    private readonly ConditionalWeakTable<TextBuffer, TextFolds> _folds = [];

    public TextEditorLayout(Rect2 area, int fontSize = TextEditorView.DefaultSize)
    {
        Area = area;
        FontSize = fontSize;
    }

    public Rect2 Area { get; set; }

    /// <summary>The code's size (its zoom); the line height, gutter and character width follow it.</summary>
    public int FontSize
    {
        get => _fontSize;
        set
        {
            if (value == _fontSize)
                return;
            _fontSize = value;
            CharWidth = UiTextMetrics.MonoCharWidth(value);
            LineHeight = MathF.Round(value * LineSpacing);
            Gutter = MathF.Round(value * GutterSpacing);
        }
    }

    private int _fontSize;

    /// <summary>One line's height at <see cref="FontSize"/>.</summary>
    public float LineHeight { get; private set; }

    /// <summary>The line numbers' column, left of the text.</summary>
    public float Gutter { get; private set; }

    /// <summary>One character's width in the monospaced face.</summary>
    public float CharWidth { get; private set; }

    /// <summary>The first line shown.</summary>
    public int Scroll { get; set; }

    /// <summary>The first column shown: the text is scrolled this many columns left under the gutter.</summary>
    public int FirstColumn { get; set; }

    /// <summary>Where the caret was drawn last frame (blinking or not); null when its line is scrolled away.</summary>
    public Rect2? CaretRect { get; set; }

    /// <summary>The editor this lays out, which its owner's signals are emitted on.</summary>
    public Entity Editor { get; set; }

    /// <summary>What the last drawing was made from; the next frame redraws only when this moves.</summary>
    internal TextEditorDrawn? Drawn { get; set; }

    /// <summary>Rows that fit: a line takes one, a note one more.</summary>
    public int VisibleRows => (int)((Area.Size.Y - Inset * 2) / LineHeight);

    /// <summary>Where the text's first column is drawn: left of <see cref="TextEdge"/> when scrolled sideways.</summary>
    public float TextLeft => TextEdge - FirstColumn * CharWidth;

    /// <summary>The left edge of the text's room, right of the gutter; text scrolled past it is hidden.</summary>
    public float TextEdge => Area.Position.X + Gutter + Inset;

    /// <summary>The right edge of the text's room, left of the overview ruler.</summary>
    public float TextRight => Area.End.X - TextEditorView.RulerWidth;

    /// <summary>Whole columns that fit between the gutter and the ruler.</summary>
    public int VisibleColumns => Math.Max(1, (int)((TextRight - TextEdge - Inset) / CharWidth));

    /// <summary>The rows drawn last frame, top to bottom: their top, their line, and for a note row the marked column.</summary>
    internal List<(float Top, int Line, int? NoteColumn)> Rows { get; } = [];

    /// <summary>Where each folded line's pill was drawn last frame: a press on one opens it.</summary>
    internal List<(Rect2 Pill, int Line)> Pills { get; } = [];

    /// <summary><paramref name="buffer"/>'s folds, brought up to date with its text.</summary>
    public TextFolds Folds(TextBuffer buffer)
    {
        TextFolds folds = _folds.GetOrCreateValue(buffer);
        folds.Update(buffer, Editor.IsNull ? null : Editor.GetComponent<TextEditor>().LineComment);
        return folds;
    }

    /// <summary>
    /// Folds the block at <paramref name="header"/>, or opens it when folded. A caret it would hide goes to the end of
    /// the header, so folding never opens again at once.
    /// </summary>
    public void ToggleFold(TextBuffer buffer, int header)
    {
        TextFolds folds = Folds(buffer);
        if (folds.IsFolded(header))
        {
            folds.Open(header);
            return;
        }

        folds.Fold(header);
        if (folds.Hiding(buffer.Line) >= 0)
            buffer.Place(header, buffer.Lines[header].Length);
    }

    /// <summary>The fold a press at <paramref name="point"/> toggles: in the gutter of a line that folds, or on a folded line's pill; null elsewhere.</summary>
    public int? FoldUnder(TextBuffer buffer, Vector2 point)
    {
        if (!Area.HasPoint(point))
            return null;
        foreach ((Rect2 pill, int line) in Pills)
        {
            if (pill.HasPoint(point))
                return line;
        }

        if (point.X >= TextEdge)
            return null;
        TextFolds folds = Folds(buffer);
        foreach ((float top, int line, int? note) in Rows)
        {
            if (note is null && point.Y >= top && point.Y < top + LineHeight)
                return folds.CanFold(line) ? line : null;
        }

        return null;
    }

    /// <summary>
    /// The line and column under a point (a note row gives its mark's place), or null outside the text.
    /// While dragging a point outside still counts: above or below it gives the line just past the edge,
    /// so holding it there scrolls.
    /// </summary>
    public (int Line, int Column)? Hit(TextBuffer buffer, Vector2 point, bool dragging = false)
    {
        if (Rows.Count == 0 || (!dragging && !Area.HasPoint(point)))
            return null;

        if (dragging)
        {
            TextFolds folds = Folds(buffer);
            int edge = point.Y < Area.Position.Y ? Math.Max(0, folds.Previous(Rows[0].Line))
                : point.Y >= Area.End.Y ? folds.Step(Rows[^1].Line, 1, buffer.Lines.Count)
                : -1;
            if (edge >= 0)
                return (edge, Column(buffer, edge, point.X));
        }

        var row = Rows[^1];
        foreach (var candidate in Rows)
        {
            if (point.Y < candidate.Top + LineHeight)
            {
                row = candidate;
                break;
            }
        }

        if (row.NoteColumn is { } column && !dragging)
            return (row.Line, Math.Max(0, column));

        return (row.Line, Column(buffer, row.Line, point.X));
    }

    /// <summary>The character under a point and the top and bottom of its row; null off the text, past a line's end, on an inlay or a note.</summary>
    public (int Line, int Column, float Top, float Bottom)? Under(TextBuffer buffer, Vector2 point)
    {
        if (!Area.HasPoint(point) || point.X < TextEdge || point.X >= TextRight)
            return null;
        foreach ((float top, int index, int? note) in Rows)
        {
            if (point.Y < top || point.Y >= top + LineHeight)
                continue;
            if (note is not null || index >= buffer.Lines.Count)
                return null;
            return CharacterAt(buffer, index, (int)((point.X - TextLeft) / CharWidth)) is { } column ? (index, column, top, top + LineHeight) : null;
        }

        return null;
    }

    /// <summary>The character drawn in column <paramref name="visual"/> of a line; null on an inlay or past the line's end.</summary>
    public int? CharacterAt(TextBuffer buffer, int line, int visual)
    {
        int shift = 0;
        foreach (TextInlay inlay in Decorate(buffer, line).Inlays)
        {
            int at = inlay.Column + shift;
            if (visual < at)
                break;
            if (visual < at + inlay.Label.Length + 1)
                return null;
            shift += inlay.Label.Length + 1;
        }

        return visual - shift < buffer.Lines[line].Length ? visual - shift : null;
    }

    /// <summary>The text column whose edge is drawn at <paramref name="visual"/> on a line, counted on past its end when <paramref name="pastEnd"/>.</summary>
    public int ColumnAt(TextBuffer buffer, int line, int visual, bool pastEnd = false) =>
        LogicalColumn(Decorate(buffer, line).Inlays, visual, pastEnd ? int.MaxValue : buffer.Lines[line].Length);

    /// <summary>Opens any fold hiding a line, then scrolls just enough to keep it, and its note if it has one, in view.</summary>
    public void Reveal(TextBuffer buffer, int line)
    {
        TextFolds folds = Folds(buffer);
        folds.Show(line);
        if (line < Scroll)
        {
            Scroll = line;
            return;
        }

        while (Scroll < line && RowsFrom(buffer, folds, Scroll, line) > VisibleRows)
            Scroll = folds.Next(Scroll);
    }

    /// <summary>Scrolls so the line under a height on the overview ruler sits in the middle of the rows shown.</summary>
    public void ScrollToRuler(TextBuffer buffer, float y)
    {
        TextFolds folds = Folds(buffer);
        int line = TextEditorView.RulerLine(TextEditorView.Ruler(Area), y, buffer.Lines.Count);
        if (folds.Hiding(line) is var header and >= 0)
            line = header;
        Scroll = folds.Step(line, -VisibleRows / 2, buffer.Lines.Count);
    }

    /// <summary>Where a text column is drawn: inlays at or before it push it right, so the caret sits after one.</summary>
    public static int VisualColumn(List<TextInlay> inlays, int column)
    {
        int visual = column;
        foreach (TextInlay inlay in inlays)
        {
            if (inlay.Column <= column)
                visual += inlay.Label.Length + 1;
        }

        return visual;
    }

    /// <summary>The owner's decoration of one line, in a scratch object that the next call reuses.</summary>
    public TextLineDecor Decorate(TextBuffer buffer, int line)
    {
        _scratch.Clear();
        if (!Editor.IsNull)
            Editor.EmitSignal(new TextDecorate(buffer, line, _scratch));
        return _scratch;
    }

    /// <summary>Scrolls sideways just enough to keep a column of a line, as drawn after its inlays, in view.</summary>
    public void RevealColumn(TextBuffer buffer, int line, int column)
    {
        if (line >= 0 && line < buffer.Lines.Count)
            FirstColumn = TextEditorView.KeepInView(FirstColumn, VisualColumn(Decorate(buffer, line).Inlays, column), VisibleColumns);
    }

    /// <summary>Scrolls sideways by <paramref name="columns"/>, no further than the longest line needs.</summary>
    public void ScrollColumns(TextBuffer buffer, int columns)
    {
        int longest = 0;
        foreach (string line in buffer.Lines)
            longest = Math.Max(longest, line.Length);
        FirstColumn = Math.Clamp(FirstColumn + columns, 0, Math.Max(FirstColumn, TextEditorView.MostFirstColumn(longest, VisibleColumns)));
    }

    /// <summary>The visual column at <paramref name="x"/>; the gutter counts as the first column shown.</summary>
    private int VisualAt(float x) => Math.Max(0, (int)MathF.Round((MathF.Max(x, TextEdge) - TextLeft) / CharWidth));

    private int Column(TextBuffer buffer, int line, float x)
    {
        int visual = VisualAt(x);
        return LogicalColumn(Decorate(buffer, line).Inlays, visual, buffer.Lines[line].Length);
    }

    /// <summary>The rows the shown lines from <paramref name="first"/> to <paramref name="last"/> take, their notes included.</summary>
    private int RowsFrom(TextBuffer buffer, TextFolds folds, int first, int last)
    {
        int rows = 0;
        for (int line = first; line <= last && line < buffer.Lines.Count; line = folds.Next(line))
        {
            rows++;
            if (Decorate(buffer, line).Mark?.Note is not null)
                rows++;
        }

        return rows;
    }

    /// <summary>The column at <paramref name="x"/> on a line, counted on past its end as if spaces followed: a box selection's edge.</summary>
    public int ColumnPastEnd(TextBuffer buffer, int line, float x) =>
        LogicalColumn(Decorate(buffer, line).Inlays, VisualAt(x), int.MaxValue);

    /// <summary>The text column drawn at a visual column; a click on an inlay lands just after it.</summary>
    private static int LogicalColumn(List<TextInlay> inlays, int visual, int length)
    {
        int shift = 0;
        foreach (TextInlay inlay in inlays)
        {
            int at = inlay.Column + shift;
            if (visual < at)
                break;
            if (visual <= at + inlay.Label.Length + 1)
                return inlay.Column;
            shift += inlay.Label.Length + 1;
        }

        return Math.Clamp(visual - shift, 0, length);
    }
}

/// <summary>Everything an editor's drawing depends on: when none of it moved, last frame's picture stands.</summary>
internal readonly record struct TextEditorDrawn(
    TextBuffer Buffer, int Version, int Line, int Column, (int Line, int Column)? Anchor, int Scroll, int FirstColumn, int FontSize, Rect2 Area,
    bool Focused, bool CaretOn, int OwnerVersion, Handle Item, int Folds, int Search, int Carets, TextOver Over);
