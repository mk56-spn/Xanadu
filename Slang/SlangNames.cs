using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// One text read once for what the name readers ask of it (<see cref="SlangRename"/>): its code with comments and
/// strings blanked, its top-level blocks, and every name's places and declarations. Asking about each name of a text
/// used to read the whole of it again, which on a shader's size took most of a second on the frame that drew it.
/// </summary>
internal sealed partial class SlangNames
{
    /// <summary>A top-level block: from <see cref="Start"/> (just after the ; or } before it) through its { at <see cref="Open"/> to <see cref="End"/>.</summary>
    internal readonly record struct Block(int Start, int Open, int End, bool Struct);

    /// <summary>Words that can come before a name without declaring it (<c>return x;</c>).</summary>
    private static readonly HashSet<string> NotTypes =
    [
        "return", "if", "else", "for", "while", "case", "break", "continue", "discard", "import", "module", "in", "out", "inout",
        "uniform", "static", "const", "public", "typedef", "using", "new", "do", "switch", "default",
    ];

    [GeneratedRegex(@"/\*.*?\*/|//[^\n]*|""(?:[^""\\\n]|\\.)*""", RegexOptions.Singleline)]
    private static partial Regex CommentsAndStrings();

    [GeneratedRegex(@"\w+")]
    private static partial Regex Word();

    // The name's terminator is only looked at, so it can still start the next declaration.
    [GeneratedRegex(@"\b([A-Za-z_]\w*)(?:\s*<[^<>;{}]*>)?(?:\s*\[[^\]\n]*\])?\s+([A-Za-z_]\w*)(?=\s*[=;,)(\[:])")]
    private static partial Regex Typed();

    [GeneratedRegex(@"\b(?:let|var|struct)\s+([A-Za-z_]\w*)\b")]
    private static partial Regex Named();

    [GeneratedRegex(@"\bstruct\b")]
    private static partial Regex StructWord();

    private readonly int[] _lineStarts;
    private readonly IReadOnlyList<string> _lines;
    private readonly Dictionary<string, List<int>> _uses = new(System.StringComparer.Ordinal);
    private readonly Dictionary<string, List<int>> _declarations = new(System.StringComparer.Ordinal);

    public SlangNames(IReadOnlyList<string> lines)
    {
        _lines = lines;
        _lineStarts = new int[lines.Count];
        for (int i = 1; i < lines.Count; i++)
            _lineStarts[i] = _lineStarts[i - 1] + lines[i - 1].Length + 1;

        // Comments and strings become spaces, so offsets stay the same and nothing in them matches.
        Code = CommentsAndStrings().Replace(string.Join('\n', lines), static m => Blank(m.Value));
        Blocks = TopBlocks(Code);
        foreach (Match word in Word().Matches(Code))
            Add(_uses, word.Value, word.Index);
        foreach (Match match in Typed().Matches(Code))
        {
            if (!NotTypes.Contains(match.Groups[1].Value) && !XsWords.BeforeAName.Contains(match.Groups[1].Value) && !MemberAt(Code, match.Index))
                Add(_declarations, match.Groups[2].Value, match.Groups[2].Index);
        }

        foreach (Match match in Named().Matches(Code))
        {
            List<int> found = Add(_declarations, match.Groups[1].Value, -1);
            found.RemoveAt(found.Count - 1);
            if (!found.Contains(match.Groups[1].Index))
                found.Add(match.Groups[1].Index);
        }
    }

    public string Code { get; }

    public List<Block> Blocks { get; }

    /// <summary>Every place the name stands as a word, in order.</summary>
    public IReadOnlyList<int> Uses(string name) => _uses.TryGetValue(name, out List<int>? found) ? found : [];

    /// <summary>
    /// Where the name is declared: after a type (<c>float x</c>, <c>State s</c>, <c>float4 shade(</c>,
    /// <c>float2[8] points</c>), after let or var, or as a struct's name.
    /// </summary>
    public List<int> Declarations(string name) => _declarations.TryGetValue(name, out List<int>? found) ? found : [];

    public int Offset(int line, int column) =>
        line < 0 || line >= _lineStarts.Length ? -1 : _lineStarts[line] + Math.Clamp(column, 0, _lines[line].Length);

    public (int Line, int Column) Place(int index)
    {
        int line = Array.BinarySearch(_lineStarts, index);
        if (line < 0)
            line = ~line - 1;
        return (line, index - (line < 0 ? 0 : _lineStarts[line]));
    }

    /// <summary>Whether a name at an offset follows a dot (a member).</summary>
    public static bool MemberAt(string code, int start)
    {
        int i = start - 1;
        while (i >= 0 && code[i] is ' ' or '\t' or '\n')
            i--;
        return i >= 0 && code[i] == '.';
    }

    private static string Blank(string text) => string.Create(text.Length, text, static (into, from) =>
    {
        for (int i = 0; i < from.Length; i++)
            into[i] = from[i] == '\n' ? '\n' : ' ';
    });

    private static List<int> Add(Dictionary<string, List<int>> into, string name, int index)
    {
        if (!into.TryGetValue(name, out List<int>? found))
            into[name] = found = [];
        found.Add(index);
        return found;
    }

    /// <summary>The top-level blocks, each with what comes before its { (so a function's parameters are its own).</summary>
    private static List<Block> TopBlocks(string code)
    {
        var blocks = new List<Block>();
        int depth = 0, region = 0, open = -1;
        for (int i = 0; i < code.Length; i++)
        {
            char c = code[i];
            if (c == '{')
            {
                if (depth++ == 0)
                    open = i;
            }
            else if (c == '}' && depth > 0 && --depth == 0)
            {
                blocks.Add(new Block(region, open, i + 1, StructWord().IsMatch(code[region..open])));
                region = i + 1;
            }
            else if (c == ';' && depth == 0)
                region = i + 1;
        }

        if (depth > 0 && open >= 0)
            blocks.Add(new Block(region, open, code.Length, StructWord().IsMatch(code[region..open])));
        return blocks;
    }
}
