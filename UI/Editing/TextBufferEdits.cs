using System.Collections.Generic;

namespace Xanadu.Ui.Editing;

/// <summary>
/// Whole-line and block editing operations on <see cref="TextBuffer"/> for Rider-style shortcuts:
/// delete line, duplicate line/selection, move lines up/down, start line below/above, join lines,
/// block comment toggle, case toggle, reformat, and file-start/end jumps.
/// </summary>
public static class TextBufferEdits
{
    /// <summary>The lines covered by the selection (omitting a trailing line at column 0), or the caret's line.</summary>
    public static (int First, int Last) SelectedLineRange(this TextBuffer buffer)
    {
        if (!buffer.HasSelection)
            return (buffer.Line, buffer.Line);
        var (start, end) = buffer.Selection;
        return (start.Line, end.Column == 0 && end.Line > start.Line ? end.Line - 1 : end.Line);
    }

    /// <summary>Ctrl+Y: deletes the current line, or every line covered by the selection.</summary>
    public static void DeleteLines(this TextBuffer buffer)
    {
        var (first, last) = buffer.SelectedLineRange();
        int col = buffer.Column;
        if (first == 0 && last == buffer.Lines.Count - 1)
        {
            buffer.SelectAll();
            buffer.DeleteSelection();
            return;
        }

        if (last + 1 < buffer.Lines.Count)
        {
            buffer.Place(first, 0);
            buffer.Place(last + 1, 0, extend: true);
            buffer.DeleteSelection();
            buffer.Place(first, col);
        }
        else
        {
            int prev = first - 1;
            buffer.Place(prev, buffer.Lines[prev].Length);
            buffer.Place(last, buffer.Lines[last].Length, extend: true);
            buffer.DeleteSelection();
            buffer.Place(prev, col);
        }
    }

    /// <summary>Ctrl+D: duplicates the selection right after itself, or duplicates the current line below it.</summary>
    public static void Duplicate(this TextBuffer buffer)
    {
        if (buffer.HasSelection)
        {
            var (_, end) = buffer.Selection;
            string selected = buffer.SelectedText;
            buffer.Place(end.Line, end.Column);
            buffer.Insert(selected);
            (int endLine, int endCol) = (buffer.Line, buffer.Column);
            buffer.Place(end.Line, end.Column);
            buffer.Place(endLine, endCol, extend: true);
            return;
        }

        (int line, int col) = (buffer.Line, buffer.Column);
        string text = buffer.Lines[line];
        buffer.Place(line, text.Length);
        buffer.Insert("\n" + text);
        buffer.Place(line + 1, col);
    }

    /// <summary>Alt+Shift+Up/Down: moves the current line (or selected lines) up or down by one line.</summary>
    public static bool MoveLines(this TextBuffer buffer, int by)
    {
        if (by == 0)
            return false;
        int step = by < 0 ? -1 : 1;
        var (first, last) = buffer.SelectedLineRange();
        if ((step < 0 && first == 0) || (step > 0 && last == buffer.Lines.Count - 1))
            return false;

        bool hadSelection = buffer.HasSelection;
        (int Line, int Column)? anchor = buffer.Anchor;
        int caretLine = buffer.Line, caretCol = buffer.Column;

        int swap = step < 0 ? first - 1 : last + 1;
        int top = Math.Min(first, swap);
        int bottom = Math.Max(last, swap);

        var reordered = new List<string>(bottom - top + 1);
        if (step < 0)
        {
            for (int i = first; i <= last; i++)
                reordered.Add(buffer.Lines[i]);
            reordered.Add(buffer.Lines[swap]);
        }
        else
        {
            reordered.Add(buffer.Lines[swap]);
            for (int i = first; i <= last; i++)
                reordered.Add(buffer.Lines[i]);
        }

        buffer.Place(top, 0);
        buffer.Place(bottom, buffer.Lines[bottom].Length, extend: true);
        buffer.Insert(string.Join('\n', reordered));

        if (hadSelection && anchor is { } a)
        {
            buffer.Place(a.Line + step, a.Column);
            buffer.Place(caretLine + step, caretCol, extend: true);
        }
        else
            buffer.Place(caretLine + step, caretCol);

        return true;
    }

    /// <summary>Shift+Enter: starts a new indented line below the current line without splitting it.</summary>
    public static void StartNewLineBelow(this TextBuffer buffer, int indent)
    {
        buffer.Place(buffer.Line, buffer.Lines[buffer.Line].Length);
        buffer.NewLine(indent: Math.Max(0, indent));
    }

    /// <summary>Ctrl+Alt+Enter: starts a new indented line above the current line.</summary>
    public static void StartNewLineAbove(this TextBuffer buffer, int indent)
    {
        int line = buffer.Line;
        int spaces = Math.Max(0, indent);
        buffer.Place(line, 0);
        buffer.Insert(new string(' ', spaces) + "\n");
        buffer.Place(line, spaces);
    }

    /// <summary>Ctrl+Shift+J: joins the current line with the next (or joins all selected lines into one).</summary>
    public static bool JoinLines(this TextBuffer buffer)
    {
        var (first, last) = buffer.SelectedLineRange();
        if (first == last)
        {
            if (first + 1 >= buffer.Lines.Count)
                return false;
            last = first + 1;
        }

        string joined = buffer.Lines[first].TrimEnd(' ');
        int joinCol = joined.Length;
        for (int i = first + 1; i <= last; i++)
        {
            string next = buffer.Lines[i].TrimStart(' ');
            if (next.Length == 0)
                continue;
            if (joined.Length > 0)
                joined += " ";
            if (i == first + 1)
                joinCol = joined.Length;
            joined += next;
        }

        buffer.Place(first, 0);
        buffer.Place(last, buffer.Lines[last].Length, extend: true);
        buffer.Insert(joined);
        buffer.Place(first, joinCol);
        return true;
    }

    /// <summary>Ctrl+Shift+/: wraps or unwraps the selection (or current line) in a <c>/* ... */</c> block comment.</summary>
    public static void ToggleBlockComment(this TextBuffer buffer)
    {
        if (buffer.HasSelection)
        {
            var (start, _) = buffer.Selection;
            string text = buffer.SelectedText;
            bool wrapped = text.Length >= 4 && text.StartsWith("/*", StringComparison.Ordinal) && text.EndsWith("*/", StringComparison.Ordinal);
            string replacement = wrapped ? text[2..^2] : $"/*{text}*/";
            buffer.Insert(replacement);
            (int endLine, int endCol) = (buffer.Line, buffer.Column);
            buffer.Place(start.Line, start.Column);
            buffer.Place(endLine, endCol, extend: true);
            return;
        }

        int line = buffer.Line;
        string textLine = buffer.Lines[line];
        int first = TextIndent.Of(textLine);
        int last = textLine.TrimEnd(' ').Length;
        if (first >= last)
        {
            buffer.Insert("/**/");
            buffer.MoveColumn(-2);
            return;
        }

        string content = textLine[first..last];
        bool isWrapped = content.Length >= 4 && content.StartsWith("/*", StringComparison.Ordinal) && content.EndsWith("*/", StringComparison.Ordinal);
        buffer.Edit(line, first, last, isWrapped ? content[2..^2] : $"/*{content}*/");
    }

    /// <summary>Ctrl+Shift+U: toggles UPPER/lower case on the selection (or the word at the caret).</summary>
    public static bool ToggleCase(this TextBuffer buffer)
    {
        if (!buffer.HasSelection)
            buffer.SelectWord(buffer.Line, buffer.Column);
        if (!buffer.HasSelection)
            return false;

        var (start, _) = buffer.Selection;
        string text = buffer.SelectedText;
        bool hasLower = false;
        foreach (char c in text)
        {
            if (char.IsLower(c))
            {
                hasLower = true;
                break;
            }
        }

        string changed = hasLower ? text.ToUpperInvariant() : text.ToLowerInvariant();
        if (changed == text)
            return false;

        buffer.Insert(changed);
        (int endLine, int endCol) = (buffer.Line, buffer.Column);
        buffer.Place(start.Line, start.Column);
        buffer.Place(endLine, endCol, extend: true);
        return true;
    }

    /// <summary>Ctrl+Alt+L: reindents the selected lines (or whole buffer) using <paramref name="indentFor"/> and trims trailing spaces.</summary>
    public static bool ReformatLines(this TextBuffer buffer, Func<TextBuffer, int, int?> indentFor)
    {
        var (first, last) = buffer.HasSelection ? buffer.SelectedLineRange() : (0, buffer.Lines.Count - 1);
        (int caretLine, int caretCol) = (buffer.Line, buffer.Column);
        bool changed = false;

        for (int line = first; line <= last; line++)
        {
            string text = buffer.Lines[line];
            string trimmed = text.Trim();
            string formatted = trimmed.Length == 0 ? "" : new string(' ', Math.Max(0, indentFor(buffer, line) ?? TextIndent.Of(text))) + trimmed;
            if (formatted == text)
                continue;
            buffer.Edit(line, 0, text.Length, formatted);
            changed = true;
        }

        if (changed)
            buffer.Place(caretLine, caretCol);
        return changed;
    }

    /// <summary>Ctrl+C / Ctrl+X with no selection: returns the current line with its trailing newline, deleting it when cutting.</summary>
    public static string CopyOrCutLine(this TextBuffer buffer, bool cut)
    {
        string copied = buffer.Lines[buffer.Line] + "\n";
        if (cut)
            buffer.DeleteLines();
        return copied;
    }

    /// <summary>Ctrl+Home: jumps to the start of the file.</summary>
    public static void FileHome(this TextBuffer buffer, bool extend = false) => buffer.Place(0, 0, extend);

    /// <summary>Ctrl+End: jumps to the end of the file.</summary>
    public static void FileEnd(this TextBuffer buffer, bool extend = false) =>
        buffer.Place(buffer.Lines.Count - 1, buffer.Lines[^1].Length, extend);
}
