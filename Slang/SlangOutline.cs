using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>One declaration straight at a file's top: its name, where the name is, and the lines it spans (all from 0).</summary>
public readonly record struct OutlineEntry(string Name, int Line, int Column, int FirstLine, int LastLine)
{
    public bool Holds(int line) => line >= FirstLine && line <= LastLine;
}

/// <summary>
/// The declarations straight at the top of a file, in order: functions (a pass, a draw, a helper) with the lines of
/// their bodies, types, and globals (<c>List&lt;Spark&gt; sparks;</c>, <c>Image glow;</c>, <c>uniform float zoom;</c>).
/// What the IDE ties a plan's names to the code with. Forgiving like <see cref="SlangSyntax"/>: what it can't read is
/// simply left out.
/// </summary>
public static partial class SlangOutline
{
    [GeneratedRegex(@"\b(?:struct|enum|interface)\s+([A-Za-z_]\w*)")]
    private static partial Regex NamedType();

    /// <summary>A function's name: the last word before the first parenthesis at the top of its head.</summary>
    [GeneratedRegex(@"([A-Za-z_]\w*)\s*(?:<[^<>()]*>\s*)?\($")]
    private static partial Regex CalledName();

    [GeneratedRegex(@"([A-Za-z_]\w*)\s*$")]
    private static partial Regex LastName();

    private static readonly HashSet<string> NotDeclarations = ["import", "typedef", "typealias", "return", "using", "module", "implementing", "__include"];

    public static List<OutlineEntry> Find(string text)
    {
        string source = Blanked(text);
        var lines = new LineStarts(source);
        var found = new List<OutlineEntry>();
        int depth = 0, start = 0, opened = -1;
        (string Name, int At)? pending = null;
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
                    found.Add(Entry(lines, body.Name, body.At, Skipped(source, opened), i));
                    pending = null;
                }
                start = i + 1;
            }
            else if (c == ';')
            {
                if (depth == 0 && Global(source, start, i) is { } global)
                    found.Add(Entry(lines, global.Name, global.At, Skipped(source, start), i));
                start = i + 1;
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

    /// <summary>What opens a body at the top: a function (its name before the parenthesis) or a type.</summary>
    private static (string Name, int At)? Headed(string source, int start, int brace)
    {
        string head = Unattributed(source[start..brace]);
        if (NamedType().Match(head) is { Success: true } type)
            return (type.Groups[1].Value, start + type.Groups[1].Index);
        int open = TopParen(head);
        if (open < 0 || CalledName().Match(head[..(open + 1)]) is not { Success: true } name || NotDeclarations.Contains(name.Groups[1].Value))
            return null;
        return (name.Groups[1].Value, start + name.Groups[1].Index);
    }

    /// <summary>A global's name: the last word before an initialiser or an array size, when the statement declares one.</summary>
    private static (string Name, int At)? Global(string source, int start, int end)
    {
        string statement = Unattributed(source[start..end]);
        int equals = statement.IndexOf('=');
        string declared = equals >= 0 ? statement[..equals] : statement;
        int bracket = declared.IndexOf('[');
        if (bracket >= 0)
            declared = declared[..bracket];
        if (declared.Contains('(') || declared.Trim().Split((char[])[' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries) is not { Length: >= 2 } words
            || NotDeclarations.Contains(words[0]) || LastName().Match(declared) is not { Success: true } name)
            return null;
        return (name.Groups[1].Value, start + name.Groups[1].Index);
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

    private static OutlineEntry Entry(LineStarts lines, string name, int at, int first, int last)
    {
        (int line, int column) = lines.Place(at);
        return new OutlineEntry(name, line, column, lines.Place(first).Line, lines.Place(last).Line);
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
