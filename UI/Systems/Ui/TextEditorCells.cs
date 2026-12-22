using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Ui.Systems.Ui;

/// <summary><c>ui.ui2d_code</c>'s <c>CodeRow</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct TextCellRow
{
    public const uint Note = 1, Folds = 2, Folded = 4;
    public uint Line, Flags, First, Count, Tint, Mark, NoteFirst, NoteCount, Pinned0, Pinned1, Guides, Bands;
}

/// <summary><c>ui.ui2d_code</c>'s <c>CodeCell</c>: the character's code and what the cell is, its colour and its fill (RGBA8, red low).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct TextCellGlyph
{
    public const uint Label = 1u << 24, Swatch = 1u << 25, Underline = 1u << 26, Dots = 1u << 27, Boxed = 1u << 28, Fold = 1u << 29, Stray = 1u << 30,
        Link = 1u << 31;
    public uint Glyph, Ink, Fill;
}

/// <summary><c>ui.ui2d_code</c>'s <c>CodeBand</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct TextCellBand
{
    public uint First, Last, Fill, Edge;
    public float Inset;
}

/// <summary>
/// A window of a text editor's rows as the cells a Spine world draws (<see cref="TextEditorWorld"/>): the same colours,
/// inlays, marks, selection, matches and folds <see cref="TextEditorDrawSystem"/> paints on a canvas, at columns
/// instead of pixels. Rows are numbered over the whole text as shown: a line not folded away is one, the note under a
/// marked line another.
/// </summary>
/// <param name="codeOf">A character's code in the world's mono face.</param>
/// <param name="packed">A colour (a theme role too) as RGBA8.</param>
public sealed class TextEditorCells(Func<char, byte> codeOf, Func<Color, uint> packed)
{
    public const int MostRows = 256, MostPinned = 16, MostCells = 24576, MostBands = 32;

    private readonly List<TextCell> _boxed = [];
    private readonly List<TextSpan> _lit = [];
    private readonly List<TextBand> _bands = [];
    private readonly List<(int Line, bool Note)> _places = [];
    private readonly List<int> _pinned = [];
    private readonly HashSet<int> _noted = [];
    private int[] _rowOf = [];
    private (TextBuffer Buffer, int Owner, int Lines)? _notedFor;
    private (TextBuffer Buffer, int Version, int Owner, int Folds)? _placedFor;

    /// <summary>The window's rows, then the pinned headers'; its cells; the bands behind its rows.</summary>
    public List<TextCellRow> Rows { get; } = [];
    public List<TextCellGlyph> Cells { get; } = [];
    public List<TextCellBand> Bands { get; } = [];

    /// <summary>The lines the owner marks (a problem), with their colour.</summary>
    public List<(int Line, Color Colour)> Marks { get; } = [];

    /// <summary>The window's first row and its rows without the pinned ones.</summary>
    public int First { get; private set; }
    public int Count { get; private set; }

    /// <summary>Rows in the whole text, and the widest line's columns.</summary>
    public int Total => _places.Count;
    public int Widest { get; private set; }

    /// <summary>The row a line is at: its fold's header when folded away.</summary>
    public int RowOf(int line) => _rowOf.Length == 0 ? 0 : _rowOf[Math.Clamp(line, 0, _rowOf.Length - 1)];

    /// <summary>The line a row belongs to.</summary>
    public int LineAt(int row) => _places.Count == 0 ? 0 : _places[Math.Clamp(row, 0, _places.Count - 1)].Line;

    /// <summary>Numbers the rows again when the text, its folds or the owner's marks changed; true when they were.</summary>
    public bool Place(in TextEditor editor)
    {
        TextBuffer buffer = editor.Buffer;
        TextEditorLayout layout = editor.Layout;
        TextFolds folds = layout.Folds(buffer);
        var key = (buffer, buffer.Version, editor.OwnerVersion, folds.Version);
        if (_placedFor == key)
            return false;
        _placedFor = key;
        Prepare(editor);
        // Asking the owner about every line is work: only when its marks or the number of lines changed.
        if (_notedFor != (buffer, editor.OwnerVersion, buffer.Lines.Count))
        {
            _notedFor = (buffer, editor.OwnerVersion, buffer.Lines.Count);
            Marks.Clear();
            _noted.Clear();
            for (int line = 0; line < buffer.Lines.Count; line++)
            {
                if (layout.Decorate(buffer, line).Mark is not { } mark)
                    continue;
                if (!mark.Dotted)
                    Marks.Add((line, mark.Colour));
                if (mark.Note is not null)
                    _noted.Add(line);
            }
        }

        _places.Clear();
        if (_rowOf.Length != buffer.Lines.Count)
            _rowOf = new int[buffer.Lines.Count];
        Widest = 0;
        for (int line = 0; line < buffer.Lines.Count; line = folds.Next(line))
        {
            Array.Fill(_rowOf, _places.Count, line, Math.Min(folds.Next(line), buffer.Lines.Count) - line);
            _places.Add((line, false));
            if (_noted.Contains(line))
                _places.Add((line, true));
            Widest = Math.Max(Widest, buffer.Lines[line].Length);
        }
        return true;
    }

    /// <summary>Makes the window from row <paramref name="first"/>: <see cref="MostRows"/> rows or as many as the cells hold.</summary>
    public void Make(in TextEditor editor, int first)
    {
        TextBuffer buffer = editor.Buffer;
        TextFolds folds = editor.Layout.Folds(buffer);
        Prepare(editor);
        Rows.Clear();
        Cells.Clear();
        Bands.Clear();
        _pinned.Clear();
        First = Math.Clamp(first, 0, Math.Max(0, Total - 1));
        int last = Math.Min(Total, First + MostRows);
        MakeBands(folds, last);
        TextSearch? search = editor.Search;
        int selected = search?.Selected(buffer) ?? -1;
        for (int row = First; row < last && Cells.Count < MostCells - 2048; row++)
        {
            (int line, bool note) = _places[row];
            TextCellRow made = note ? MakeNote(editor, line) : MakeLine(editor, folds, line, selected);
            (made.Pinned0, made.Pinned1) = Pin(folds, line);
            for (int band = 0; band < Bands.Count; band++)
            {
                if (row >= Bands[band].First && row <= Bands[band].Last)
                    made.Bands |= 1u << band;
            }
            Rows.Add(made);
        }
        Count = Rows.Count;
        // The headers pinned while one of these rows is on top, in the rows after them.
        foreach (int header in _pinned)
            Rows.Add(MakeLine(editor, folds, header, -1) with { Flags = 0 });
        Span<TextCellRow> rows = CollectionsMarshal.AsSpan(Rows);
        for (int i = 0; i < Count; i++)
        {
            if (rows[i].Pinned0 != 0)
                rows[i].Pinned0 += (uint)Count;
            if (rows[i].Pinned1 != 0)
                rows[i].Pinned1 += (uint)Count;
        }
    }

    private void Prepare(in TextEditor editor)
    {
        _boxed.Clear();
        _lit.Clear();
        _bands.Clear();
        editor.Layout.Editor.EmitSignal(new TextPrepare(editor.Buffer, _boxed, _lit, _bands));
    }

    private (uint, uint) Pin(TextFolds folds, int line)
    {
        IReadOnlyList<int> headers = StickyHeaders.Over(line, folds);
        return (headers.Count > 0 ? PlaceOf(headers[0]) : 0, headers.Count > 1 ? PlaceOf(headers[1]) : 0);

        uint PlaceOf(int header)
        {
            int at = _pinned.IndexOf(header);
            if (at < 0 && _pinned.Count < MostPinned)
            {
                at = _pinned.Count;
                _pinned.Add(header);
            }
            return (uint)(at + 1);
        }
    }

    private void MakeBands(TextFolds folds, int end)
    {
        foreach (TextBand band in _bands)
        {
            int first = RowOf(band.FirstLine), last = RowOf(band.LastLine);
            if (last + 1 < Total && _places[last + 1].Note)
                last++;
            if (last < First || first >= end || Bands.Count == MostBands)
                continue;
            Bands.Add(new TextCellBand { First = (uint)first, Last = (uint)last, Fill = packed(band.Fill), Edge = packed(band.Edge), Inset = band.Inset });
        }
    }

    private TextCellRow MakeNote(in TextEditor editor, int line)
    {
        TextLineMark mark = editor.Layout.Decorate(editor.Buffer, line).Mark ?? default;
        int first = Cells.Count;
        Pad(first, TextIndent.Of(editor.Buffer.Lines[line]));
        Write("└ " + mark.Note, packed(mark.Colour));
        return new TextCellRow { Line = (uint)line, Flags = TextCellRow.Note, First = (uint)first, Count = (uint)(Cells.Count - first), Tint = TintOf(mark) };
    }

    private TextCellRow MakeLine(in TextEditor editor, TextFolds folds, int line, int selected)
    {
        TextBuffer buffer = editor.Buffer;
        TextLineDecor decor = editor.Layout.Decorate(buffer, line);
        string text = buffer.Lines[line];
        int first = Cells.Count, guides = TextEditorDrawSystem.GuideLevel(buffer, line) * TextBuffer.Indent;
        WriteText(text, decor);
        int length = Cells.Count - first;

        if (TextIndent.Misaligned(text))
            Flag(decor, first, guides, TextIndent.Of(text), TextCellGlyph.Stray);
        Select(buffer, buffer.HasSelection ? buffer.Selection : null, decor, first, line);
        if (editor.Carets.Any(buffer))
        {
            foreach (TextCaret caret in editor.Carets.Extra)
                Select(buffer, caret.HasSelection ? caret.Selection : null, decor, first, line);
        }
        foreach (TextSpan span in _lit)
        {
            if (span.Line == line)
                Fill(first, At(decor, span.Column), At(decor, span.Column) + span.Length, span.Fill);
        }
        if (editor.Over.Flash is { } flash && flash.Line == line)
            Fill(first, At(decor, flash.Column), At(decor, flash.Column) + flash.Length, flash.Fill);
        if (editor.Over.Link is { } link && link.Line == line && link.Column + link.Length <= text.Length)
        {
            Flag(decor, first, link.Column, link.Column + link.Length, TextCellGlyph.Link);
            foreach (ref TextCellGlyph cell in CollectionsMarshal.AsSpan(Cells).Slice(first + At(decor, link.Column), link.Length))
                cell.Ink = packed(link.Fill);
        }
        if (editor.Search is { } search)
        {
            for (int i = search.FirstOn(line); i < search.Matches.Count && search.Matches[i].Line == line; i++)
            {
                TextMatch match = search.Matches[i];
                Fill(first, At(decor, match.Column), At(decor, match.Column + match.Length), i == selected ? UiCodeRole.CurrentMatch : UiCodeRole.Match);
            }
        }
        foreach (TextCell cell in _boxed)
        {
            if (cell.Line == line)
                Flag(decor, first, cell.Column, cell.Column + 1, TextCellGlyph.Boxed);
        }
        if (decor.Mark is { Underline: >= 0 } marked)
        {
            int from = Math.Clamp(marked.Underline, 0, text.Length), to = from;
            while (to < text.Length && (char.IsLetterOrDigit(text[to]) || text[to] == '_'))
                to++;
            Flag(decor, first, from, Math.Max(to, from + 1), marked.Dotted ? TextCellGlyph.Dots : TextCellGlyph.Underline);
        }
        if (folds.IsFolded(line))
        {
            Pad(first, length + 1);
            Write(folds.Hidden(buffer, line), packed(UiCodeRole.Inlay), TextCellGlyph.Fold);
        }

        var row = new TextCellRow
        {
            Line = (uint)line,
            Flags = (folds.CanFold(line) ? TextCellRow.Folds : 0) | (folds.IsFolded(line) ? TextCellRow.Folded : 0),
            First = (uint)first,
            Count = (uint)(Cells.Count - first),
            Tint = decor.Mark is { } tinted ? TintOf(tinted) : 0,
            Mark = decor.Mark is { } mark ? packed(mark.Colour) : 0,
            Guides = (uint)guides,
        };
        if (decor.RightNote is var (note, colour))
        {
            row.NoteFirst = (uint)Cells.Count;
            Write(note, packed(colour));
            row.NoteCount = (uint)(Cells.Count - (int)row.NoteFirst);
        }
        return row;
    }

    private uint TintOf(TextLineMark mark) => mark.Tint.A == 0f ? 0 : packed(mark.Tint);

    /// <summary>A line's characters in their runs' colours, its inlays and swatches before the columns they sit at.</summary>
    private void WriteText(string text, TextLineDecor decor)
    {
        uint plain = packed(UiCodeRole.Plain);
        int inlay = 0, run = 0;
        uint ink = plain;
        int until = -1;
        for (int column = 0; column <= text.Length; column++)
        {
            for (; inlay < decor.Inlays.Count && decor.Inlays[inlay].Column <= column; inlay++)
                WriteInlay(decor.Inlays[inlay]);
            if (column == text.Length)
                return;
            while (run < decor.Runs.Count && decor.Runs[run].End <= column)
                run++;
            if (run < decor.Runs.Count && decor.Runs[run].Start <= column)
            {
                if (until != run)
                    (ink, until) = (packed(decor.Runs[run].Colour), run);
                Cells.Add(new TextCellGlyph { Glyph = codeOf(text[column]), Ink = ink });
            }
            else
                Cells.Add(new TextCellGlyph { Glyph = codeOf(text[column]), Ink = plain });
        }
    }

    private void WriteInlay(TextInlay inlay)
    {
        uint length = (uint)Math.Min(inlay.Label.Length, 255);
        for (uint i = 0; i <= length; i++)
        {
            uint code = i < length ? codeOf(inlay.Label[(int)i]) : ' ';
            Cells.Add(inlay.Swatch is { } swatch
                ? new TextCellGlyph { Glyph = i == 0 ? ' ' | TextCellGlyph.Swatch : ' ', Ink = packed(swatch) }
                : new TextCellGlyph { Glyph = code | i << 8 | length << 16 | TextCellGlyph.Label });
        }
    }

    private void Write(string text, uint ink, uint flags = 0)
    {
        foreach (char character in text)
            Cells.Add(new TextCellGlyph { Glyph = codeOf(character) | flags, Ink = ink });
    }

    /// <summary>Blank cells until the row starting at <paramref name="first"/> has <paramref name="columns"/>.</summary>
    private void Pad(int first, int columns)
    {
        while (Cells.Count - first < columns)
            Cells.Add(new TextCellGlyph { Glyph = ' ' });
    }

    private static int At(TextLineDecor decor, int column) => TextEditorLayout.VisualColumn(decor.Inlays, column);

    /// <summary>The selected part of a line; a line the selection runs past shows one more column for its line break.</summary>
    private void Select(TextBuffer buffer, ((int Line, int Column) Start, (int Line, int Column) End)? selection, TextLineDecor decor, int first, int line)
    {
        if (selection is not var (start, end) || line < start.Line || line > end.Line)
            return;
        int from = At(decor, line == start.Line ? start.Column : 0), to = line == end.Line ? end.Column : buffer.Lines[line].Length;
        // The end stops before an inlay sitting right at it, so the inlay isn't taken into the selection.
        int drawn = to;
        foreach (TextInlay inlay in decor.Inlays)
        {
            if (inlay.Column < to)
                drawn += inlay.Label.Length + 1;
        }
        Fill(first, from, drawn + (line < end.Line ? 1 : 0), UiCodeRole.Selection);
    }

    private void Flag(TextLineDecor decor, int first, int from, int to, uint flag)
    {
        (from, to) = (At(decor, from), At(decor, to - 1) + 1);
        Pad(first, to);
        Span<TextCellGlyph> cells = CollectionsMarshal.AsSpan(Cells);
        for (int at = first + from; at < first + to; at++)
            cells[at].Glyph |= flag;
    }

    /// <summary>Lays a colour over the fills of columns [from, to).</summary>
    private void Fill(int first, int from, int to, Color colour)
    {
        if (to <= from)
            return;
        Pad(first, to);
        uint over = packed(colour);
        Span<TextCellGlyph> cells = CollectionsMarshal.AsSpan(Cells);
        for (int at = first + from; at < first + to; at++)
            cells[at].Fill = Over(cells[at].Fill, over);
    }

    private static uint Over(uint under, uint over)
    {
        float a = (over >> 24) / 255f, b = (under >> 24) / 255f * (1 - a), sum = a + b;
        if (b <= 0f || sum <= 0f)
            return over;
        uint mixed = (uint)(sum * 255f + 0.5f) << 24;
        for (int shift = 0; shift < 24; shift += 8)
            mixed |= (uint)((((over >> shift) & 255) * a + ((under >> shift) & 255) * b) / sum + 0.5f) << shift;
        return mixed;
    }
}
