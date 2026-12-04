using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Ui.Editing;

/// <summary>
/// A template put into a <see cref="TextBuffer"/> and being filled in: its fields are tracked as the text changes, the
/// current one selected so typing replaces it, and an edit inside a field is copied to every field of the same name.
/// Tab (<see cref="Move"/> 1) goes to the next field and past the last to the template's end, Shift+Tab back one; Enter
/// or Esc (<see cref="Finish"/>) go to the end. It stops by itself when the caret leaves the current field, or an edit
/// lands outside it (an undo, a paste of lines).
/// </summary>
public sealed class LiveTemplate
{
    /// <summary>One field's place in the buffer; <see cref="Length"/> follows its text as it is edited.</summary>
    private sealed class Place(string name, int line, int column, int length)
    {
        public readonly string Name = name;
        public readonly int Line = line;
        public int Column = column;
        public int Length = length;
    }

    private readonly List<Place> _places = [];
    private List<string> _names = [];
    private int _at;
    private Place? _end;

    /// <summary>The lines as they were after the last change it saw: an edit is found by comparing.</summary>
    private string[] _seen = [];

    public bool Active { get; private set; }

    /// <summary>The name of the field the caret is in; null when none is under way.</summary>
    public string? Current => Active ? _names[_at] : null;

    public void Stop()
    {
        Active = false;
        _places.Clear();
        _end = null;
    }

    /// <summary>
    /// Puts <paramref name="template"/> in at the caret (over the selection) and selects its first field; with no field,
    /// the caret goes to its end and nothing stays under way.
    /// </summary>
    public void Insert(TextBuffer buffer, TextTemplate template)
    {
        Stop();
        buffer.DeleteSelection();
        (int line, int column) = (buffer.Line, buffer.Column);
        buffer.Insert(template.Text);
        foreach (TemplateField field in template.Fields)
        {
            (int l, int c) = template.Place(field.Start, line, column);
            _places.Add(new Place(field.Name, l, c, field.Length));
        }

        (int endLine, int endColumn) = template.Place(template.End, line, column);
        _end = new Place(TextTemplate.EndName, endLine, endColumn, 0);
        _names = [.. template.Names];
        if (_names.Count == 0)
        {
            buffer.Place(endLine, endColumn);
            Stop();
            return;
        }

        Active = true;
        _at = 0;
        Select(buffer);
    }

    /// <summary>Tab (1) or Shift+Tab (-1): the next or the field before; past the last field the caret goes to the end and it stops.</summary>
    public void Move(TextBuffer buffer, int by)
    {
        if (!Active)
            return;
        int to = _at + by;
        if (to >= _names.Count)
        {
            Finish(buffer);
            return;
        }

        _at = Math.Max(0, to);
        Select(buffer);
    }

    /// <summary>Enter or Esc: the caret goes to the template's end and it stops.</summary>
    public void Finish(TextBuffer buffer)
    {
        if (_end is { } end)
            buffer.Place(end.Line, end.Column);
        Stop();
    }

    /// <summary>Selects the current field's first place, the caret at its end.</summary>
    private void Select(TextBuffer buffer)
    {
        Place place = _places.First(p => p.Name == _names[_at]);
        buffer.Place(place.Line, place.Column);
        buffer.Place(place.Line, place.Column + place.Length, extend: true);
        _seen = [.. buffer.Lines];
    }

    /// <summary>
    /// After the text or the caret moved: an edit inside the current field goes to every field of its name; any other
    /// edit, or the caret leaving the field, stops it. Call it once the frame's edits are made.
    /// </summary>
    public void Follow(TextBuffer buffer)
    {
        if (!Active)
            return;
        IReadOnlyList<string> lines = buffer.Lines;
        int changed = -1;
        if (lines.Count != _seen.Length)
        {
            Stop();
            return;
        }

        for (int i = 0; i < lines.Count; i++)
        {
            if (ReferenceEquals(lines[i], _seen[i]) || lines[i] == _seen[i])
                continue;
            if (changed >= 0)
            {
                Stop();
                return;
            }

            changed = i;
        }

        if (changed >= 0 && !Edited(buffer, changed))
        {
            Stop();
            return;
        }

        if (!CaretIn(buffer))
            Stop();
    }

    /// <summary>Takes an edit of one line: true when it was inside a field of the current name, then copied to the rest.</summary>
    private bool Edited(TextBuffer buffer, int line)
    {
        string before = _seen[line], after = buffer.Lines[line];
        int moved = after.Length - before.Length;
        Place? edited = _places.Find(p => p.Name == _names[_at] && p.Line == line
            && p.Length + moved >= 0
            && string.CompareOrdinal(before, 0, after, 0, p.Column) == 0
            && before.AsSpan(p.Column + p.Length).SequenceEqual(after.AsSpan(p.Column + p.Length + moved)));
        if (edited is null)
            return false;

        Shift(line, edited.Column + edited.Length, moved, edited);
        edited.Length += moved;
        string value = after.Substring(edited.Column, edited.Length);
        foreach (Place other in _places.Where(p => p != edited && p.Name == edited.Name).ToList())
        {
            int from = other.Column, length = other.Length;
            buffer.Edit(other.Line, from, from + length, value);
            Shift(other.Line, from + length, value.Length - length, other);
            other.Length = value.Length;
        }

        _seen = [.. buffer.Lines];
        return true;
    }

    /// <summary>Every place on <paramref name="line"/> from <paramref name="from"/> on, but <paramref name="skip"/>, moves by <paramref name="by"/> columns.</summary>
    private void Shift(int line, int from, int by, Place skip)
    {
        foreach (Place place in _end is null ? _places : _places.Append(_end))
        {
            if (place != skip && place.Line == line && place.Column >= from)
                place.Column += by;
        }
    }

    private bool CaretIn(TextBuffer buffer) =>
        _places.Exists(p => p.Name == _names[_at] && p.Line == buffer.Line && p.Column <= buffer.Column && buffer.Column <= p.Column + p.Length);

    /// <summary>Every field's place, the current name's marked, for drawing.</summary>
    public IEnumerable<(int Line, int Column, int Length, bool Current)> Fields =>
        Active ? _places.Select(p => (p.Line, p.Column, p.Length, p.Name == _names[_at])) : [];
}
