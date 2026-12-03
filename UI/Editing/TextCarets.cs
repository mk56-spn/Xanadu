using System.Collections.Generic;

namespace Xanadu.Ui.Editing;

/// <summary>One caret beyond a buffer's own, and where its selection started (null: none).</summary>
public readonly record struct TextCaret(int Line, int Column, (int Line, int Column)? Anchor = null)
{
    public (int Line, int Column) Place => (Line, Column);

    /// <summary>Its selection's ends in text order (both the caret with none).</summary>
    public ((int Line, int Column) Start, (int Line, int Column) End) Selection =>
        Anchor is { } anchor && anchor.CompareTo(Place) < 0 ? (anchor, Place) : (Place, Anchor ?? Place);

    public bool HasSelection => Anchor is { } anchor && anchor != Place;
}

/// <summary>
/// The carets a buffer has beyond its own (Rider's multiple carets: Alt+click, Alt+J): each edit or move is done at
/// every caret in turn through the buffer's own editing, the last caret in the text first, so the places of those
/// still to come never move, and the ones done are shifted by what each edit added or took away. The buffer's own
/// caret stays the primary one, the one the view follows.
/// </summary>
public sealed class TextCarets
{
    private readonly List<TextCaret> _extra = [];

    /// <summary>The buffer the carets are in; another buffer shown in the editor drops them.</summary>
    private TextBuffer? _buffer;

    /// <summary>Goes up whenever a caret is added, moved or dropped, for whoever draws them.</summary>
    public int Version { get; private set; }

    /// <summary>The carets beyond the buffer's own, in text order.</summary>
    public IReadOnlyList<TextCaret> Extra => _extra;

    /// <summary>Whether <paramref name="buffer"/> has more than its own caret.</summary>
    public bool Any(TextBuffer buffer)
    {
        if (_buffer != buffer)
            Clear();
        return _extra.Count > 0;
    }

    public void Clear()
    {
        if (_extra.Count == 0 && _buffer is null)
            return;
        _extra.Clear();
        _buffer = null;
        Version++;
    }

    /// <summary>Adds a caret (with a selection when <paramref name="anchor"/> is given) at a place; one already there is taken away instead.</summary>
    public void Toggle(TextBuffer buffer, int line, int column, (int Line, int Column)? anchor = null)
    {
        Any(buffer);
        _buffer = buffer;
        var caret = new TextCaret(line, column, anchor);
        int at = _extra.FindIndex(other => other.Place == caret.Place);
        if (at >= 0)
            _extra.RemoveAt(at);
        else if ((buffer.Line, buffer.Column) == caret.Place)
        {
            // The buffer's own caret: the last extra one takes its place, unless it is the only one.
            if (_extra.Count == 0)
                return;
            Restore(buffer, _extra[^1]);
            _extra.RemoveAt(_extra.Count - 1);
        }
        else
        {
            // The new caret becomes the primary, so the view follows it; the old primary joins the rest.
            _extra.Add(Own(buffer));
            Restore(buffer, caret);
        }

        Sort();
        Version++;
    }

    /// <summary>Puts every caret's selection, the primary's included, in text order, for copying.</summary>
    public List<string> SelectedTexts(TextBuffer buffer)
    {
        var texts = new List<string>();
        TextCaret own = Own(buffer);
        foreach (TextCaret caret in All(buffer))
        {
            Restore(buffer, caret);
            texts.Add(buffer.HasSelection ? buffer.SelectedText : buffer.Lines[buffer.Line]);
        }

        Restore(buffer, own);
        return texts;
    }

    /// <summary>
    /// Does <paramref name="edit"/> at every caret, the last in the text first; <paramref name="edit"/> gets the caret's
    /// index in text order. Carets that end up in one place become one.
    /// </summary>
    public void Each(TextBuffer buffer, Action<TextBuffer, int> edit)
    {
        _buffer = buffer;
        List<TextCaret> all = All(buffer);
        int primary = all.FindIndex(caret => caret.Place == (buffer.Line, buffer.Column));
        // Offsets into the whole text, kept for the carets already done; the ones to come are before every edit so far.
        var done = new (int Caret, int? Anchor)[all.Count];
        for (int i = all.Count - 1; i >= 0; i--)
        {
            int before = Length(buffer);
            Restore(buffer, all[i]);
            edit(buffer, i);
            int moved = Length(buffer) - before;
            for (int j = i + 1; j < all.Count; j++)
                done[j] = (done[j].Caret + moved, done[j].Anchor + moved);
            done[i] = (Offset(buffer, buffer.Line, buffer.Column), buffer.Anchor is { } anchor ? Offset(buffer, anchor.Line, anchor.Column) : null);
        }

        _extra.Clear();
        TextCaret own = default;
        for (int i = 0; i < all.Count; i++)
        {
            (int line, int column) = Place(buffer, done[i].Caret);
            TextCaret caret = new(line, column, done[i].Anchor is { } anchor ? Place(buffer, anchor) : null);
            if (i == primary)
                own = caret;
            else
                _extra.Add(caret);
        }

        Restore(buffer, own);
        _extra.RemoveAll(caret => caret.Place == own.Place);
        Sort();
        for (int i = _extra.Count - 1; i > 0; i--)
        {
            if (_extra[i].Place == _extra[i - 1].Place)
                _extra.RemoveAt(i);
        }

        Version++;
    }

    /// <summary>Every caret, the buffer's own among them, in text order (by where their selections start).</summary>
    private List<TextCaret> All(TextBuffer buffer)
    {
        var all = new List<TextCaret>(_extra) { Own(buffer) };
        all.Sort((a, b) => a.Selection.Start.CompareTo(b.Selection.Start));
        return all;
    }

    private static TextCaret Own(TextBuffer buffer) => new(buffer.Line, buffer.Column, buffer.HasSelection ? buffer.Anchor : null);

    private void Sort() => _extra.Sort((a, b) => a.Selection.Start.CompareTo(b.Selection.Start));

    /// <summary>Makes <paramref name="caret"/> the buffer's own caret and selection.</summary>
    private static void Restore(TextBuffer buffer, TextCaret caret)
    {
        if (caret.Anchor is { } anchor)
        {
            buffer.Place(anchor.Line, anchor.Column);
            buffer.Place(caret.Line, caret.Column, extend: true);
        }
        else
            buffer.Place(caret.Line, caret.Column);
    }

    private static int Length(TextBuffer buffer)
    {
        int length = buffer.Lines.Count - 1;
        foreach (string line in buffer.Lines)
            length += line.Length;
        return length;
    }

    private static int Offset(TextBuffer buffer, int line, int column)
    {
        int offset = column;
        for (int i = 0; i < line; i++)
            offset += buffer.Lines[i].Length + 1;
        return offset;
    }

    private static (int Line, int Column) Place(TextBuffer buffer, int offset)
    {
        for (int line = 0; line < buffer.Lines.Count; line++)
        {
            if (offset <= buffer.Lines[line].Length)
                return (line, Math.Max(0, offset));
            offset -= buffer.Lines[line].Length + 1;
        }

        return (buffer.Lines.Count - 1, buffer.Lines[^1].Length);
    }
}
