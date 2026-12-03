using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Ui.Editing;

/// <summary>One place a search found: <see cref="Length"/> columns from <see cref="Column"/> of a line.</summary>
public readonly record struct TextMatch(int Line, int Column, int Length)
{
    public (int Line, int Column) Start => (Line, Column);
    public (int Line, int Column) End => (Line, Column + Length);
}

/// <summary>
/// A find over a <see cref="TextBuffer"/>: what to look for, how (case, whole words, a regular expression), and every
/// place it is, kept up to date with the text. Matches never cross a line. It steps the selection from match to
/// match and replaces one or all of them, a regular expression's groups (<c>$1</c>) going into the replacement.
/// </summary>
public sealed class TextSearch
{
    /// <summary>Matches past this many aren't looked for: a search for one letter in a long text stays quick.</summary>
    public const int Most = 5000;

    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(50);

    private readonly List<TextMatch> _matches = [];
    private (TextBuffer? Buffer, int Version, string Query, bool Case, bool Words, bool Regex) _found;
    private Regex? _regex;

    public string Query { get; set; } = "";
    public bool MatchCase { get; set; }
    public bool WholeWord { get; set; }
    public bool Regex { get; set; }

    /// <summary>Why the regular expression can't be read; null when it can (or isn't one).</summary>
    public string? Error { get; private set; }

    /// <summary>Goes up whenever the matches change, for whoever draws them.</summary>
    public int Version { get; private set; }

    /// <summary>The matches in text order, as of the last <see cref="Update"/>.</summary>
    public IReadOnlyList<TextMatch> Matches => _matches;

    /// <summary>Finds the matches again when the text or the search changed since the last time.</summary>
    public IReadOnlyList<TextMatch> Update(TextBuffer buffer)
    {
        var wanted = (buffer, buffer.Version, Query, MatchCase, WholeWord, Regex);
        if (_found == wanted)
            return _matches;
        _found = wanted;
        Version++;
        _matches.Clear();
        Error = null;
        _regex = null;
        if (Query.Length == 0)
            return _matches;

        string pattern = Regex ? Query : System.Text.RegularExpressions.Regex.Escape(Query);
        if (WholeWord)
            pattern = $@"(?<![\w]){pattern}(?![\w])";
        try
        {
            _regex = new Regex(pattern, (MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant, Timeout);
        }
        catch (ArgumentException error)
        {
            Error = error.Message;
            return _matches;
        }

        try
        {
            for (int line = 0; line < buffer.Lines.Count && _matches.Count < Most; line++)
            {
                for (Match match = _regex.Match(buffer.Lines[line]); match.Success && _matches.Count < Most; match = match.NextMatch())
                {
                    // An empty match (^, \b) marks no text: skip it, as every editor does.
                    if (match.Length > 0)
                        _matches.Add(new TextMatch(line, match.Index, match.Length));
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            Error = "too slow to search";
        }

        return _matches;
    }

    /// <summary>The match the selection is exactly on, or -1.</summary>
    public int Selected(TextBuffer buffer)
    {
        if (!buffer.HasSelection)
            return -1;
        var (start, end) = buffer.Selection;
        int index = First(start);
        return index < _matches.Count && _matches[index].Start == start && _matches[index].End == end ? index : -1;
    }

    /// <summary>
    /// The match a step lands on from the caret: forward, the first starting after the selection's start (at the caret
    /// itself when <paramref name="here"/>); back, the last starting before it. Wraps round; -1 with no matches.
    /// </summary>
    public int Step(TextBuffer buffer, bool forward, bool here = false)
    {
        if (_matches.Count == 0)
            return -1;
        (int Line, int Column) from = buffer.HasSelection ? buffer.Selection.Start : (buffer.Line, buffer.Column);
        int index = First(from);
        if (forward)
        {
            if (!here && index < _matches.Count && _matches[index].Start == from)
                index++;
            return index % _matches.Count;
        }

        return (index - 1 + _matches.Count) % _matches.Count;
    }

    /// <summary>Selects match <paramref name="index"/>, the caret at its end.</summary>
    public void Select(TextBuffer buffer, int index)
    {
        TextMatch match = _matches[index];
        buffer.Place(match.Line, match.Column);
        buffer.Place(match.Line, match.Column + match.Length, extend: true);
    }

    /// <summary>What match <paramref name="index"/> turns into: the replacement as typed, or with a regular expression's groups filled in.</summary>
    public string Replacement(TextBuffer buffer, int index, string replacement)
    {
        if (!Regex || _regex is null)
            return replacement;
        TextMatch match = _matches[index];
        Match found = _regex.Match(buffer.Lines[match.Line], match.Column);
        return found.Success && found.Index == match.Column ? found.Result(replacement) : replacement;
    }

    /// <summary>Replaces the selected match and selects the next one; false when the selection isn't on a match (it steps to one instead).</summary>
    public bool ReplaceSelected(TextBuffer buffer, string replacement)
    {
        Update(buffer);
        int index = Selected(buffer);
        if (index < 0)
        {
            if (Step(buffer, forward: true, here: true) is var next and >= 0)
                Select(buffer, next);
            return false;
        }

        TextMatch match = _matches[index];
        buffer.Edit(match.Line, match.Column, match.Column + match.Length, Replacement(buffer, index, replacement));
        buffer.Place(match.Line, match.Column + Replacement(buffer, index, replacement).Length);
        Update(buffer);
        if (Step(buffer, forward: true, here: true) is var after and >= 0)
            Select(buffer, after);
        return true;
    }

    /// <summary>Replaces every match, last first so the earlier places stay put; returns how many.</summary>
    public int ReplaceAll(TextBuffer buffer, string replacement)
    {
        Update(buffer);
        var texts = new string[_matches.Count];
        for (int i = 0; i < _matches.Count; i++)
            texts[i] = Replacement(buffer, i, replacement);
        for (int i = _matches.Count - 1; i >= 0; i--)
            buffer.Edit(_matches[i].Line, _matches[i].Column, _matches[i].Column + _matches[i].Length, texts[i]);
        return texts.Length;
    }

    /// <summary>The first match at or after <paramref name="place"/> (a binary search; the count when none is).</summary>
    private int First((int Line, int Column) place)
    {
        int low = 0, high = _matches.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (_matches[middle].Start.CompareTo(place) < 0)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }

    /// <summary>The first match on or after line <paramref name="line"/>, for drawing a line's matches.</summary>
    public int FirstOn(int line) => First((line, 0));
}
