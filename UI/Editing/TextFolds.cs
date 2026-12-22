using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Ui.Editing;

/// <summary>
/// Which blocks of a text can fold and which are folded. A block is a pair of braces over several lines; it folds to
/// its header, the line holding the <c>{</c>, or the line above when the brace stands alone on its own (a method or a
/// struct written with the brace under it). Folded, every line after the header up to the closing brace is hidden.
/// A run of <c>using</c> or <c>import</c> lines folds to its first, and starts folded when a text is first read.
/// Braces in line comments, <c>/* */</c> comments (where line comments are <c>//</c>) and quotes don't count.
/// </summary>
/// <remarks>
/// Kept for one buffer and brought up to date with <see cref="Update"/>: an edit above a fold moves it with its lines,
/// one that rewrites its header opens it, and one inside it leaves it folded.
/// </remarks>
public sealed partial class TextFolds
{
    [GeneratedRegex(@"^\s*(?:__exported\s+)?(?:using|import)\s+[\w.]+(?:\s+as\s+\w+)?\s*;")]
    private static partial Regex Using();

    /// <summary>Each header's last hidden line: the closing brace's.</summary>
    private readonly Dictionary<int, int> _ends = [];

    /// <summary>The headers that are a run of usings' first line.</summary>
    private readonly HashSet<int> _usings = [];

    private readonly SortedSet<int> _folded = [];
    private string[] _seen = [];
    private int _version = -1;

    /// <summary>Goes up whenever a block folds or opens: what the drawing depends on besides the text.</summary>
    public int Version { get; private set; }

    /// <summary>The folded headers, top to bottom.</summary>
    public IReadOnlyCollection<int> Folded => _folded;

    /// <summary>Reads the blocks again when the text changed since the last call, moving the folds with their lines.</summary>
    public void Update(TextBuffer buffer, string? lineComment)
    {
        if (buffer.Version == _version)
            return;
        _version = buffer.Version;
        bool first = System.Array.TrueForAll(_seen, string.IsNullOrWhiteSpace);
        Shift(buffer.Lines);
        Read(buffer.Lines, lineComment);
        if (_folded.RemoveWhere(header => !_ends.ContainsKey(header)) > 0)
            Version++;
        if (!first)
            return;
        foreach (int header in _usings)
            Fold(header);
        Show(buffer.Line);
    }

    /// <summary>What a folded header's pill says of the lines it hides: a block's closing line, or how many more usings.</summary>
    public string Hidden(TextBuffer buffer, int header)
    {
        if (_usings.Contains(header))
            return $"… {Enumerable.Range(header + 1, _ends[header] - header).Count(line => Using().IsMatch(buffer.Lines[line]))} more";
        // The brace the header opens is hidden with the block when it stands on the next line: the pill shows it.
        return (buffer.Lines[header].TrimEnd().EndsWith('{') ? "… " : "{ … ") + buffer.Lines[_ends[header]].Trim();
    }

    public bool CanFold(int line) => _ends.ContainsKey(line);

    public bool IsFolded(int line) => _folded.Contains(line);

    /// <summary>A header's last hidden line, the closing brace's.</summary>
    public int EndOf(int header) => _ends[header];

    /// <summary>The outermost folded header hiding <paramref name="line"/>, or -1 when it shows.</summary>
    public int Hiding(int line)
    {
        foreach (int header in _folded)
        {
            if (header >= line)
                break;
            if (_ends[header] >= line)
                return header;
        }

        return -1;
    }

    /// <summary>The headers of every block of braces <paramref name="line"/> sits inside (not heads), outermost first.</summary>
    public List<int> Enclosing(int line)
    {
        var headers = new List<int>();
        foreach ((int header, int end) in _ends)
        {
            if (header < line && end >= line && !_usings.Contains(header))
                headers.Add(header);
        }

        headers.Sort();
        return headers;
    }

    /// <summary>The innermost block <paramref name="line"/> is the header of or sits in, or -1 outside every block.</summary>
    public int BlockAt(int line)
    {
        if (_ends.ContainsKey(line))
            return line;
        int found = -1;
        foreach ((int header, int end) in _ends)
        {
            if (header < line && end >= line && header > found)
                found = header;
        }

        return found;
    }

    public void Fold(int header)
    {
        if (_ends.ContainsKey(header) && _folded.Add(header))
            Version++;
    }

    public void Open(int header)
    {
        if (_folded.Remove(header))
            Version++;
    }

    /// <summary>Folds every foldable block in the text.</summary>
    public void FoldAll()
    {
        bool changed = false;
        foreach (int header in _ends.Keys)
            changed |= _folded.Add(header);
        if (changed)
            Version++;
    }

    /// <summary>Opens every folded block in the text.</summary>
    public void OpenAll()
    {
        if (_folded.Count == 0)
            return;
        _folded.Clear();
        Version++;
    }

    /// <summary>Opens every fold hiding <paramref name="line"/>.</summary>
    public void Show(int line)
    {
        if (_folded.RemoveWhere(header => header < line && _ends[header] >= line) > 0)
            Version++;
    }

    /// <summary>The next line shown after a shown one; past a folded header, the line after its block.</summary>
    public int Next(int line) => _folded.Contains(line) ? _ends[line] + 1 : line + 1;

    /// <summary>The line shown before a shown one: a folded block above it shows as its header.</summary>
    public int Previous(int line) => Hiding(line - 1) is var header and >= 0 ? header : line - 1;

    /// <summary><paramref name="by"/> shown lines on from <paramref name="line"/>, kept in a text of <paramref name="count"/> lines.</summary>
    public int Step(int line, int by, int count)
    {
        for (; by > 0 && Next(line) < count; by--)
            line = Next(line);
        for (; by < 0 && line > 0; by++)
            line = Previous(line);
        return line;
    }

    /// <summary>
    /// Moves the folds with their lines: the lines that stayed the same at the top and the bottom of the text pin the
    /// edit between them; a fold above it stays, one below moves by the lines added, one whose header it rewrote opens.
    /// </summary>
    private void Shift(IReadOnlyList<string> lines)
    {
        int before = _seen.Length, now = lines.Count, top = 0, bottom = 0;
        while (top < before && top < now && string.Equals(_seen[top], lines[top], System.StringComparison.Ordinal))
            top++;
        while (bottom < before - top && bottom < now - top
               && string.Equals(_seen[before - 1 - bottom], lines[now - 1 - bottom], System.StringComparison.Ordinal))
            bottom++;
        int added = now - before;
        if (_folded.Count > 0 && added != 0)
        {
            int[] folded = [.. _folded];
            _folded.Clear();
            foreach (int header in folded)
            {
                if (header < top)
                    _folded.Add(header);
                else if (header >= before - bottom)
                    _folded.Add(header + added);
            }

            Version++;
        }

        _seen = [.. lines];
    }

    /// <summary>Every block in the text: each brace's line paired with its closing one's, a header for each; and each run of usings, blank lines between them included.</summary>
    private void Read(IReadOnlyList<string> lines, string? lineComment)
    {
        _ends.Clear();
        _usings.Clear();
        int run = -1;
        var open = new Stack<int>();
        bool blockComments = lineComment == "//", inComment = false;
        for (int index = 0; index < lines.Count; index++)
        {
            string line = lines[index];
            char quote = '\0';
            if (!inComment && Using().IsMatch(line))
            {
                run = run < 0 ? index : run;
                if (index > run)
                {
                    _usings.Add(run);
                    _ends[run] = index;
                }
            }
            else if (!string.IsNullOrWhiteSpace(line))
                run = -1;

            for (int at = 0; at < line.Length; at++)
            {
                char c = line[at];
                bool next(char wanted) => at + 1 < line.Length && line[at + 1] == wanted;
                if (inComment)
                {
                    if (c == '*' && next('/'))
                    {
                        inComment = false;
                        at++;
                    }
                }
                else if (quote != '\0')
                {
                    if (c == '\\')
                        at++;
                    else if (c == quote)
                        quote = '\0';
                }
                else if (lineComment is { Length: > 0 } && string.CompareOrdinal(line, at, lineComment, 0, lineComment.Length) == 0)
                    break;
                else if (blockComments && c == '/' && next('*'))
                {
                    inComment = true;
                    at++;
                }
                else if (c is '"' or '\'')
                    quote = c;
                else if (c == '{')
                    open.Push(index);
                else if (c == '}' && open.Count > 0 && open.Pop() is var opened && index > opened)
                    Add(lines, opened, index);
            }
        }
    }

    private void Add(IReadOnlyList<string> lines, int opened, int closed)
    {
        int header = opened;
        if (opened > 0 && lines[opened].TrimStart().StartsWith('{')
            && lines[opened - 1].Trim() is { Length: > 0 } above && !above.EndsWith(';') && !above.EndsWith('{') && !above.EndsWith('}'))
            header = opened - 1;
        if (!_ends.TryGetValue(header, out int end) || closed > end)
            _ends[header] = closed;
    }
}
