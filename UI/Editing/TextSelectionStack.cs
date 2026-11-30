using System.Collections.Generic;

namespace Xanadu.Ui.Editing;

/// <summary>
/// Rider's Ctrl+W / Ctrl+Shift+W (Extend / Shrink Selection): remembers each widened selection so
/// shrinking walks back through the exact steps; any other edit or caret move resets the stack.
/// </summary>
public sealed class TextSelectionStack
{
    private readonly record struct SavedSelection((int Line, int Column)? Anchor, int Line, int Column);

    private readonly Stack<SavedSelection> _stack = [];
    private TextBuffer? _buffer;
    private int _version = -1;
    private SavedSelection _last;

    /// <summary>Widens the selection by one structural step: word, brackets, line, enclosing block, whole file.</summary>
    public bool Extend(TextBuffer buffer)
    {
        Sync(buffer);
        var current = new SavedSelection(buffer.Anchor, buffer.Line, buffer.Column);
        var (start, end) = buffer.Selection;

        if (NextRange(buffer, start, end) is not { } next)
            return false;

        _stack.Push(current);
        Apply(buffer, next.Start, next.End);
        Record(buffer);
        return true;
    }

    /// <summary>Shrinks the selection back to the previous step pushed by <see cref="Extend"/>.</summary>
    public bool Shrink(TextBuffer buffer)
    {
        Sync(buffer);
        if (_stack.Count == 0)
            return false;

        SavedSelection previous = _stack.Pop();
        if (previous.Anchor is { } anchor)
        {
            buffer.Place(anchor.Line, anchor.Column);
            buffer.Place(previous.Line, previous.Column, extend: true);
        }
        else
            buffer.Place(previous.Line, previous.Column);

        Record(buffer);
        return true;
    }

    private void Sync(TextBuffer buffer)
    {
        var now = new SavedSelection(buffer.Anchor, buffer.Line, buffer.Column);
        if (!ReferenceEquals(_buffer, buffer) || _version != buffer.Version || _last != now)
            _stack.Clear();
    }

    private void Record(TextBuffer buffer)
    {
        _buffer = buffer;
        _version = buffer.Version;
        _last = new SavedSelection(buffer.Anchor, buffer.Line, buffer.Column);
    }

    private static void Apply(TextBuffer buffer, (int Line, int Column) start, (int Line, int Column) end)
    {
        buffer.Place(start.Line, start.Column);
        buffer.Place(end.Line, end.Column, extend: true);
    }

    private static ((int Line, int Column) Start, (int Line, int Column) End)? NextRange(
        TextBuffer buffer, (int Line, int Column) start, (int Line, int Column) end)
    {
        var candidates = new List<((int Line, int Column) Start, (int Line, int Column) End)>();

        // 1. Word at caret (single-line only).
        if (start.Line == end.Line && WordAt(buffer.Lines[start.Line], start.Column) is { } word)
            candidates.Add(((start.Line, word.Start), (start.Line, word.End)));

        // 2. Enclosing bracket pairs (inner content, then including delimiters).
        foreach (var pair in EnclosingBrackets(buffer, start, end))
        {
            var innerStart = StepRight(buffer, pair.Open);
            if (Compare(innerStart, pair.Close) <= 0)
                candidates.Add((innerStart, pair.Close));
            candidates.Add((pair.Open, StepRight(buffer, pair.Close)));
        }

        // 3. Current line: trimmed content, then full line.
        if (start.Line == end.Line)
        {
            string line = buffer.Lines[start.Line];
            int indent = TextIndent.Of(line);
            int trimmedEnd = line.TrimEnd(' ').Length;
            if (indent < trimmedEnd)
                candidates.Add(((start.Line, indent), (start.Line, trimmedEnd)));
            candidates.Add(((start.Line, 0), (start.Line, line.Length)));
            if (start.Line + 1 < buffer.Lines.Count)
                candidates.Add(((start.Line, 0), (start.Line + 1, 0)));
        }

        // 4. Whole file.
        candidates.Add(((0, 0), (buffer.Lines.Count - 1, buffer.Lines[^1].Length)));

        // Pick the smallest candidate that strictly contains [start, end].
        ((int Line, int Column) Start, (int Line, int Column) End)? best = null;
        foreach (var candidate in candidates)
        {
            if (!StrictlyContains(candidate.Start, candidate.End, start, end))
                continue;
            if (best is null || StrictlyContains(best.Value.Start, best.Value.End, candidate.Start, candidate.End))
                best = candidate;
        }

        return best;
    }

    private static (int Start, int End)? WordAt(string line, int column)
    {
        if (line.Length == 0)
            return null;
        int at = Math.Min(column, line.Length - 1);
        if (!IsWord(line[at]) && column > 0 && IsWord(line[column - 1]))
            at = column - 1;
        if (!IsWord(line[at]))
            return null;
        int start = at, end = at + 1;
        while (start > 0 && IsWord(line[start - 1]))
            start--;
        while (end < line.Length && IsWord(line[end]))
            end++;
        return (start, end);
    }

    private static List<((int Line, int Column) Open, (int Line, int Column) Close)> EnclosingBrackets(
        TextBuffer buffer, (int Line, int Column) start, (int Line, int Column) end)
    {
        var open = new Stack<(char Char, int Line, int Column)>();
        var result = new List<((int Line, int Column) Open, (int Line, int Column) Close)>();
        for (int l = 0; l < buffer.Lines.Count; l++)
        {
            string line = buffer.Lines[l];
            for (int c = 0; c < line.Length; c++)
            {
                char ch = line[c];
                if (ch is '(' or '[' or '{')
                    open.Push((ch, l, c));
                else if (ch is ')' or ']' or '}' && open.Count > 0 && Matches(open.Peek().Char, ch))
                {
                    var o = open.Pop();
                    var openPos = (o.Line, o.Column);
                    var closePos = (l, c);
                    var afterClose = StepRight(buffer, closePos);
                    if (Compare(openPos, start) <= 0 && Compare(end, afterClose) <= 0)
                        result.Add((openPos, closePos));
                }
            }
        }

        return result;
    }

    private static bool Matches(char open, char close) =>
        (open == '(' && close == ')') || (open == '[' && close == ']') || (open == '{' && close == '}');

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static (int Line, int Column) StepRight(TextBuffer buffer, (int Line, int Column) pos) =>
        pos.Column < buffer.Lines[pos.Line].Length ? (pos.Line, pos.Column + 1) : (pos.Line, pos.Column);

    private static int Compare((int Line, int Column) a, (int Line, int Column) b) =>
        a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Column.CompareTo(b.Column);

    private static bool StrictlyContains(
        (int Line, int Column) outerStart, (int Line, int Column) outerEnd,
        (int Line, int Column) innerStart, (int Line, int Column) innerEnd) =>
        Compare(outerStart, innerStart) <= 0 && Compare(innerEnd, outerEnd) <= 0
        && (outerStart != innerStart || outerEnd != innerEnd);
}
