using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>What kind of top-level declaration an <see cref="OutlineEntry"/> is.</summary>
public enum OutlineKind
{
    Function,
    Fragment,
    System,
    Type,
    Global,
}

/// <summary>One declaration straight at a file's top: its name, where the name is, the lines it spans (all from 0) and its kind.</summary>
public readonly record struct OutlineEntry(string Name, int Line, int Column, int FirstLine, int LastLine, OutlineKind Kind = OutlineKind.Function)
{
    public bool Holds(int line) => line >= FirstLine && line <= LastLine;

    public string KindLabel => Kind switch
    {
        OutlineKind.Fragment => "fragment", OutlineKind.System => "system", OutlineKind.Type => "type", OutlineKind.Global => "global", _ => "function",
    };
}

/// <summary>
/// The declarations straight at the top of a file, in order: systems, fragment functions (<c>shade</c> or called from
/// <c>each fragment</c>), helper functions (brace- or <c>=&gt;</c>-bodied), types (<c>struct</c>, <c>component</c>,
/// <c>tag</c>, <c>enum</c>, <c>interface</c>), and globals (<c>list</c>, <c>image</c>, <c>resource</c>, <c>uniform</c>, …).
/// What the IDE ties a plan's names and File Structure to the code with. Forgiving like <see cref="SlangSyntax"/>: what it
/// can't read is simply left out.
/// </summary>
public static partial class SlangOutline
{
    [GeneratedRegex(@"^\s*system\s+([A-Za-z_]\w*)\b")]
    private static partial Regex SystemHead();

    [GeneratedRegex(@"\b(?:struct|enum|interface|component|event|relation|prefab)\s+([A-Za-z_]\w*)")]
    private static partial Regex NamedType();

    [GeneratedRegex(@"\bsingleton\s+([A-Za-z_]\w*)")]
    private static partial Regex SingletonDecl();

    [GeneratedRegex(@"^\s*(?:public\s+)?(?:inbox|outbox)\s+[\w.]+\s+([A-Za-z_]\w*)")]
    private static partial Regex BoxDecl();

    [GeneratedRegex(@"^\s*(?:public\s+)?colour\s+[A-Za-z_]\w*\s*\([^)]*\bPixel\b")]
    private static partial Regex LookHead();

    [GeneratedRegex(@"^\s*(?:public\s+)?void\s+([A-Za-z_]\w*)\s*\(\s*\)\s*$")]
    private static partial Regex ZeroArgVoid();

    [GeneratedRegex(@"^(?:if|else|switch|case|default|for|break)\b|^\s*(?:[A-Za-z_]\w*\s*\.\s*)?[A-Za-z_]\w*\s*\([^;]*\)\s*;")]
    private static partial Regex ListLine();

    [GeneratedRegex(@"^\s*(?:[A-Za-z_]\w*\s*\.\s*)?([A-Za-z_]\w*)\s*\([^;]*\)\s*;")]
    private static partial Regex StepCallLine();

    [GeneratedRegex(@"^\s*(?:public\s+)?tag\s+([A-Za-z_]\w*)\s*$")]
    private static partial Regex TagDecl();

    /// <summary>A Spine pool, whose settings are a brace block: <c>pool Buffer binds[1] { … };</c>.</summary>
    [GeneratedRegex(@"^\s*(?:public\s+)?pool\s+\w+\s+([A-Za-z_]\w*)")]
    private static partial Regex PoolHead();

    /// <summary>A function's name: the last word before the first parenthesis at the top of its head.</summary>
    [GeneratedRegex(@"([A-Za-z_]\w*)\s*(?:<[^<>()]*>\s*)?\($")]
    private static partial Regex CalledName();

    [GeneratedRegex(@"([A-Za-z_]\w*)\s*$")]
    private static partial Regex LastName();

    [GeneratedRegex(@"\beach\s+fragment\b")]
    private static partial Regex EachFragment();

    [GeneratedRegex(@"\b([A-Za-z_]\w*)\s*\(")]
    private static partial Regex CallWord();

    private static readonly HashSet<string> NotDeclarations = ["import", "use", "typedef", "typealias", "return", "using", "module", "implementing", "__include"];

    public static List<OutlineEntry> Find(string text, IEnumerable<string>? others = null)
    {
        string source = Blanked(text);
        var lines = new LineStarts(source);
        var found = new List<OutlineEntry>();
        int depth = 0, start = 0, opened = -1;
        (string Name, int At, OutlineKind Kind)? pending = null;
        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            if (c == '{')
            {
                if (depth == 0)
                    (pending, opened) = (Headed(source, start, i), start);
                depth++;
                start = i + 1;
            }
            else if (c == '}')
            {
                depth = Math.Max(0, depth - 1);
                if (depth == 0 && pending is { } body)
                {
                    found.Add(Entry(lines, body.Name, body.At, Skipped(source, opened), i, body.Kind));
                    pending = null;
                }
                start = i + 1;
            }
            else if (c == ';')
            {
                if (depth == 0 && Statement(source, start, i) is { } stmt)
                    found.Add(Entry(lines, stmt.Name, stmt.At, Skipped(source, start), i, stmt.Kind));
                start = i + 1;
            }
        }

        if (found.Exists(entry => entry.Kind == OutlineKind.Function))
        {
            HashSet<string> fragments = FragmentCalls(source);
            if (others is not null)
            {
                foreach (string other in others)
                    fragments.UnionWith(FragmentCalls(Blanked(other)));
            }

            for (int i = 0; i < found.Count; i++)
            {
                if (found[i].Kind == OutlineKind.Function && (found[i].Name == "shade" || fragments.Contains(found[i].Name)))
                    found[i] = found[i] with { Kind = OutlineKind.Fragment };
            }
        }

        return found;
    }

    /// <summary>The declaration holding a line: the innermost-starting one, so a global on a function's line doesn't hide it.</summary>
    public static OutlineEntry? At(IReadOnlyList<OutlineEntry> outline, int line)
    {
        OutlineEntry? holding = null;
        foreach (OutlineEntry entry in outline)
            if (entry.Holds(line))
                holding = entry;
        return holding;
    }

    /// <summary>What opens a body at the top: a system, a type, or a function (its name before the parenthesis).</summary>
    private static (string Name, int At, OutlineKind Kind)? Headed(string source, int start, int brace)
    {
        string head = Unattributed(source[start..brace]);
        if (SystemHead().Match(head) is { Success: true } system)
            return (system.Groups[1].Value, start + system.Groups[1].Index, OutlineKind.System);
        if (PoolHead().Match(head) is { Success: true } pool)
            return (pool.Groups[1].Value, start + pool.Groups[1].Index, OutlineKind.Global);
        if (SingletonDecl().Match(head) is { Success: true } singleton)
            return (singleton.Groups[1].Value, start + singleton.Groups[1].Index, OutlineKind.Global);
        if (NamedType().Match(head) is { Success: true } type)
            return (type.Groups[1].Value, start + type.Groups[1].Index, OutlineKind.Type);
        int open = TopParen(head);
        if (open < 0 || CalledName().Match(head[..(open + 1)]) is not { Success: true } name || NotDeclarations.Contains(name.Groups[1].Value))
            return null;
        return (name.Groups[1].Value, start + name.Groups[1].Index, LookHead().IsMatch(head) ? OutlineKind.Fragment : OutlineKind.Function);
    }

    /// <summary>A top-level semicolon-ended declaration: an expression-bodied function (<c>=&gt;</c>), a <c>tag</c>, or a global.</summary>
    private static (string Name, int At, OutlineKind Kind)? Statement(string source, int start, int end)
    {
        string statement = Unattributed(source[start..end]);
        int arrow = statement.IndexOf("=>", StringComparison.Ordinal);
        if (arrow > 0)
        {
            string head = statement[..arrow];
            int open = TopParen(head);
            if (open >= 0 && CalledName().Match(head[..(open + 1)]) is { Success: true } fn && !NotDeclarations.Contains(fn.Groups[1].Value))
                return (fn.Groups[1].Value, start + fn.Groups[1].Index, OutlineKind.Function);
        }

        if (TagDecl().Match(statement) is { Success: true } tag)
            return (tag.Groups[1].Value, start + tag.Groups[1].Index, OutlineKind.Type);
        if (BoxDecl().Match(statement) is { Success: true } box)
            return (box.Groups[1].Value, start + box.Groups[1].Index, OutlineKind.Global);

        int equals = statement.IndexOf('=');
        string declared = equals >= 0 ? statement[..equals] : statement;
        int bracket = declared.IndexOf('[');
        if (bracket >= 0)
            declared = declared[..bracket];
        if (declared.Contains('(') || declared.Trim().Split((char[])[' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries) is not { Length: >= 2 } words
            || NotDeclarations.Contains(words[0]) || LastName().Match(declared) is not { Success: true } name)
            return null;
        return (name.Groups[1].Value, start + name.Groups[1].Index, OutlineKind.Global);
    }

    /// <summary>Line ranges (0-based, inclusive) of every <c>each fragment … { … }</c> block in <paramref name="text"/>.</summary>
    public static List<(int FirstLine, int LastLine)> FragmentBlocks(string text)
    {
        string source = Blanked(text);
        var lines = new LineStarts(source);
        var blocks = new List<(int, int)>();
        foreach (Match match in EachFragment().Matches(source))
        {
            int open = source.IndexOf('{', match.Index + match.Length);
            if (open < 0)
                continue;
            int depth = 0, close = source.Length - 1;
            for (int i = open; i < source.Length; i++)
            {
                depth += source[i] == '{' ? 1 : source[i] == '}' ? -1 : 0;
                if (depth == 0)
                {
                    close = i;
                    break;
                }
            }

            blocks.Add((lines.Place(match.Index).Line, lines.Place(close).Line));
        }

        return blocks;
    }

    /// <summary>
    /// Zero-based lines of step calls (<c>Foo();</c>) inside frame-list functions (<c>Frame</c>, <c>Start</c>, or any
    /// <c>void Name()</c> whose body holds only list statements and calls), so the editor can mark dispatches apart from
    /// inline helper calls inside systems.
    /// </summary>
    public static List<int> ListStepLines(string text)
    {
        string source = Blanked(text);
        string[] raw = text.Replace("\r\n", "\n").Split('\n');
        var lines = new LineStarts(source);
        var stepLines = new List<int>();
        int depth = 0, start = 0, opened = -1;
        string? pending = null;
        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            if (c == '{')
            {
                if (depth == 0)
                {
                    string head = Unattributed(source[start..i]);
                    Match m = ZeroArgVoid().Match(head);
                    (pending, opened) = m.Success ? (m.Groups[1].Value, i) : (null, -1);
                }
                depth++;
                start = i + 1;
            }
            else if (c == '}')
            {
                depth = Math.Max(0, depth - 1);
                if (depth == 0 && pending is not null && opened >= 0)
                {
                    int first = lines.Place(opened).Line;
                    int last = lines.Place(i).Line;
                    bool isList = pending is "Frame" or "Start";
                    var calls = new List<int>();
                    bool onlyList = true;
                    for (int ln = first + 1; ln < last; ln++)
                    {
                        string trimmed = raw[ln].Trim();
                        if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed is "{" or "}" or "};")
                            continue;
                        if (StepCallLine().Match(trimmed) is { Success: true } call && call.Groups[1].Value is not ("if" or "for" or "switch" or "while"))
                            calls.Add(ln);
                        else if (!ListLine().IsMatch(trimmed))
                            onlyList = false;
                    }
                    if (calls.Count > 0 && (isList || onlyList))
                        stepLines.AddRange(calls);
                    pending = null;
                }
                start = i + 1;
            }
            else if (c == ';' && depth == 0)
                start = i + 1;
        }
        return stepLines;
    }

    /// <summary>Every function name called inside an <c>each fragment … { … }</c> block of <paramref name="source"/>.</summary>
    private static HashSet<string> FragmentCalls(string source)
    {
        var calls = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in EachFragment().Matches(source))
        {
            int open = source.IndexOf('{', match.Index + match.Length);
            if (open < 0)
                continue;
            int depth = 0, close = source.Length;
            for (int i = open; i < source.Length; i++)
            {
                depth += source[i] == '{' ? 1 : source[i] == '}' ? -1 : 0;
                if (depth == 0)
                {
                    close = i;
                    break;
                }
            }

            foreach (Match call in CallWord().Matches(source[open..close]))
                calls.Add(call.Groups[1].Value);
        }

        return calls;
    }

    /// <summary>The first parenthesis outside any angle brackets; -1 without one.</summary>
    private static int TopParen(string head)
    {
        int angles = 0;
        for (int i = 0; i < head.Length; i++)
        {
            if (head[i] == '<')
                angles++;
            else if (head[i] == '>')
                angles = Math.Max(0, angles - 1);
            else if (head[i] == '(' && angles == 0)
                return i;
        }
        return -1;
    }

    /// <summary>Attributes (<c>[Pass(64, over: n)]</c>) become spaces of their length, so places stay the source's.</summary>
    private static string Unattributed(string text)
    {
        var chars = text.ToCharArray();
        int depth = 0;
        for (int i = 0; i < chars.Length; i++)
        {
            bool attribute = depth > 0 || (chars[i] == '[' && Leading(chars, i));
            if (chars[i] == '[' && attribute)
                depth++;
            else if (chars[i] == ']' && depth > 0)
                depth--;
            else if (!attribute)
                continue;
            if (chars[i] != '\n')
                chars[i] = ' ';
        }
        return new string(chars);
    }

    /// <summary>A bracket is an attribute's when only spaces or other attributes come before it in the statement.</summary>
    private static bool Leading(char[] chars, int at)
    {
        for (int i = at - 1; i >= 0; i--)
            if (!char.IsWhiteSpace(chars[i]))
                return false;
        return true;
    }

    /// <summary>Where a statement's text starts, past the spaces and line ends before it.</summary>
    private static int Skipped(string source, int start)
    {
        while (start < source.Length && char.IsWhiteSpace(source[start]))
            start++;
        return start;
    }

    private static OutlineEntry Entry(LineStarts lines, string name, int at, int first, int last, OutlineKind kind)
    {
        (int line, int column) = lines.Place(at);
        return new OutlineEntry(name, line, column, lines.Place(first).Line, lines.Place(last).Line, kind);
    }

    /// <summary>Comments, strings and preprocessor lines become spaces of the same length.</summary>
    private static string Blanked(string text) =>
        Regex.Replace(text, @"/\*.*?\*/|//[^\n]*|""(?:\\.|[^""\\])*""|^[ \t]*#[^\n]*", m => Regex.Replace(m.Value, @"[^\n]", " "),
            RegexOptions.Singleline | RegexOptions.Multiline);

    private sealed class LineStarts
    {
        private readonly List<int> _starts = [0];

        public LineStarts(string source)
        {
            for (int i = 0; i < source.Length; i++)
                if (source[i] == '\n')
                    _starts.Add(i + 1);
        }

        public (int Line, int Column) Place(int at)
        {
            int line = _starts.BinarySearch(at);
            if (line < 0)
                line = ~line - 1;
            return (line, at - _starts[line]);
        }
    }
}
