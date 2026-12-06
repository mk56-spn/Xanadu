using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>A refactor worked out: what it is called, its edits (all in the text as it was) and where the caret goes after.</summary>
/// <param name="Caret">Where the caret goes once the edits are in (in the new text), on the name made, for renaming it.</param>
public sealed record SlangRefactor(string Title, IReadOnlyList<SlangEdit> Edits, (int Line, int Column)? Caret = null);

/// <summary>
/// Extract variable and Inline variable, worked out from the text as it is: each gives a <see cref="SlangRefactor"/>,
/// or null where it doesn't apply. Extract function is <see cref="SlangExtractFunction"/>. Like the rest of the
/// editor's reading, forgiving and textual: comments and strings are left out (<see cref="SlangNames"/>).
/// </summary>
public static partial class SlangRefactors
{
    public const string ExtractVariableTitle = "Extract variable";
    public const string InlineVariableTitle = "Inline variable";

    [GeneratedRegex(@"^(?:[A-Za-z_]\w*|\d[\w.]*|[A-Za-z_]\w*(?:\s*\.\s*[A-Za-z_]\w*)+)$")]
    private static partial Regex Simple();

    /// <summary>
    /// The selection (<paramref name="from"/> to <paramref name="to"/>, an expression inside a function) into
    /// <c>let name = …;</c> on the line before its statement, the selection becoming the name.
    /// </summary>
    public static SlangRefactor? ExtractVariable(IReadOnlyList<string> lines, (int Line, int Column) from, (int Line, int Column) to)
    {
        var text = new SlangNames(lines);
        string code = text.Code;
        int start = text.Offset(from.Line, from.Column), end = text.Offset(to.Line, to.Column);
        while (start < end && char.IsWhiteSpace(code[start]))
            start++;
        while (end > start && char.IsWhiteSpace(code[end - 1]))
            end--;
        if (start >= end || !Expression(code, start, end) || Function(text, start) is not { } body || start <= body.Open)
            return null;

        int statement = StatementStart(code, body.Open, start);
        (int line, int _) = text.Place(statement);
        string indent = new(' ', lines[line].Length - lines[line].TrimStart().Length);
        string value = Collapsed(Original(lines, text, start, end));
        string name = Unique(text, NameFor(value));
        (int startLine, int startColumn) = text.Place(start);
        (int endLine, int endColumn) = text.Place(end);
        return new SlangRefactor(ExtractVariableTitle,
        [
            new SlangEdit(startLine, startColumn, endColumn, name, endLine),
            new SlangEdit(line, 0, 0, $"{indent}let {name} = {value};\n"),
        ], (startLine + 1, startColumn + name.Length));
    }

    /// <summary>
    /// The local at the caret (a <c>let</c>, <c>var</c> or typed one, given its value where declared and never written
    /// after) put in place of each use, bracketed where its value needs it, and its declaration taken away.
    /// </summary>
    public static SlangRefactor? InlineVariable(IReadOnlyList<string> lines, int line, int column)
    {
        var text = new SlangNames(lines);
        string code = text.Code;
        var names = XSlang.Names.Of([string.Join('\n', lines)]);
        if ((SlangRename.Find(names, line, column) ?? (column > 0 ? SlangRename.Find(names, line, column - 1) : null)) is not { } found)
            return null;
        var places = found.Places.Select(p => text.Offset(p.Line, p.Column)).Order().ToList();
        int declared = places.FirstOrDefault(p => text.Declarations(found.Name).Contains(p), -1);
        if (declared < 0 || Function(text, declared) is not { } body || declared <= body.Open)
            return null;

        // The declaration: from its statement's start, past "name =", to its ';'.
        int statement = StatementStart(code, body.Open, declared);
        int equals = Skip(code, declared + found.Name.Length);
        if (equals >= code.Length || code[equals] != '=' || code[equals + 1] == '=')
            return null;
        int semicolon = StatementEnd(code, equals + 1);
        if (semicolon < 0 || code[statement..declared].Contains(','))
            return null;
        List<int> uses = places.Where(p => p != declared).ToList();
        if (uses.Count == 0 || uses.Exists(u => u < declared || Written(code, u, found.Name.Length)))
            return null;

        string value = Collapsed(Original(lines, text, Skip(code, equals + 1), Trimmed(code, semicolon)));
        if (TopComma(value))
            return null;
        bool simple = Simple().IsMatch(value) || Wrapped(value) || Call(value);
        var edits = new List<SlangEdit>();
        foreach (int use in uses)
        {
            (int l, int c) = text.Place(use);
            bool alone = Alone(code, use, use + found.Name.Length);
            edits.Add(new SlangEdit(l, c, c + found.Name.Length, simple || alone ? value : $"({value})"));
        }

        // The declaration goes with its whole lines when nothing else is on them.
        (int firstLine, int firstColumn) = text.Place(statement);
        (int lastLine, int lastColumn) = text.Place(semicolon + 1);
        bool whole = lines[firstLine][..firstColumn].Trim().Length == 0 && lines[lastLine][lastColumn..].Trim().Length == 0 && lastLine + 1 < lines.Count;
        edits.Add(whole ? new SlangEdit(firstLine, 0, 0, "", lastLine + 1) : new SlangEdit(firstLine, firstColumn, lastColumn, "", lastLine));
        (int useLine, int useColumn) = text.Place(uses[0]);
        int removed = whole ? lastLine + 1 - firstLine : lastLine - firstLine;
        return new SlangRefactor(InlineVariableTitle, edits, (useLine - removed, useLine == lastLine && !whole ? useColumn - (lastColumn - firstColumn) : useColumn));
    }

    /// <summary>Whether code[start..end) reads as a whole expression: its brackets balanced, no statement or assignment in it.</summary>
    internal static bool Expression(string code, int start, int end)
    {
        int depth = 0;
        for (int i = start; i < end; i++)
        {
            char c = code[i];
            if (c is '(' or '[')
                depth++;
            else if (c is ')' or ']' && --depth < 0)
                return false;
            else if (c is ';' or '{' or '}')
                return false;
            else if (c == '=' && (i + 1 >= end || code[i + 1] != '=') && (i == start || code[i - 1] is not ('=' or '!' or '<' or '>')))
                return false;
        }

        // An operator at either end leaves half an expression.
        return depth == 0 && code[start] is not ('*' or '/' or '+' or '%' or '&' or '|' or '^' or '?' or ':' or '.' or ',' or '<' or '>')
               && code[end - 1] is not ('*' or '/' or '+' or '-' or '%' or '&' or '|' or '^' or '?' or ':' or '.' or ',' or '<' or '>' or '!');
    }

    /// <summary>The top-level function block round an offset (its body is past <see cref="SlangNames.Block.Open"/>); null outside one.</summary>
    internal static SlangNames.Block? Function(SlangNames text, int at) =>
        text.Blocks.FindIndex(b => b.Start <= at && at < b.End) is var i and >= 0 && text.Blocks[i] is { Struct: false, Open: >= 0 } block ? block : null;

    /// <summary>Where the statement holding an offset starts: past the last <c>;</c>, <c>{</c> or <c>}</c> outside brackets before it.</summary>
    internal static int StatementStart(string code, int open, int at)
    {
        int start = open + 1, depth = 0;
        for (int i = open + 1; i < at; i++)
        {
            char c = code[i];
            if (c is '(' or '[')
                depth++;
            else if (c is ')' or ']')
                depth = Math.Max(0, depth - 1);
            else if (c is ';' or '{' or '}' && depth == 0)
                start = i + 1;
        }

        return Skip(code, start);
    }

    /// <summary>The <c>;</c> ending the statement going on at an offset, outside brackets; -1 when a brace comes first.</summary>
    internal static int StatementEnd(string code, int from)
    {
        int depth = 0;
        for (int i = from; i < code.Length; i++)
        {
            char c = code[i];
            if (c is '(' or '[')
                depth++;
            else if (c is ')' or ']')
                depth--;
            else if (c == ';' && depth == 0)
                return i;
            else if (c is '{' or '}')
                return -1;
        }

        return -1;
    }

    /// <summary>Whether the name at an offset is written there: assigned, stepped, or a part of it assigned.</summary>
    internal static bool Written(string code, int at, int length)
    {
        int before = at - 1;
        while (before >= 0 && char.IsWhiteSpace(code[before]))
            before--;
        if (before >= 1 && code[before] == code[before - 1] && code[before] is '+' or '-')
            return true;
        int i = at + length;
        // Past members and indexes: a.x = 1 and a[0] = 1 write a.
        while (true)
        {
            i = Skip(code, i);
            if (i < code.Length && code[i] == '.')
                for (i = Skip(code, i + 1); i < code.Length && (char.IsLetterOrDigit(code[i]) || code[i] == '_'); i++) { }
            else if (i < code.Length && code[i] == '[' && Close(code, i) is var close and > 0)
                i = close + 1;
            else
                break;
        }

        if (i + 1 < code.Length && code[i] == code[i + 1] && code[i] is '+' or '-')
            return true;
        if (i < code.Length && code[i] == '=' && (i + 1 >= code.Length || code[i + 1] != '='))
            return true;
        return i + 1 < code.Length && code[i] is '+' or '-' or '*' or '/' or '%' or '&' or '|' or '^' && code[i + 1] == '=';
    }

    private static int Close(string code, int open)
    {
        int depth = 0;
        for (int i = open; i < code.Length; i++)
        {
            depth += code[i] is '(' or '[' ? 1 : code[i] is ')' or ']' ? -1 : 0;
            if (depth == 0)
                return i;
            if (code[i] is ';' or '{' or '}')
                return -1;
        }

        return -1;
    }

    internal static int Skip(string code, int at)
    {
        while (at < code.Length && char.IsWhiteSpace(code[at]))
            at++;
        return at;
    }

    private static int Trimmed(string code, int end)
    {
        while (end > 0 && char.IsWhiteSpace(code[end - 1]))
            end--;
        return end;
    }

    /// <summary>The original text (comments and all) of an offset range.</summary>
    internal static string Original(IReadOnlyList<string> lines, SlangNames text, int start, int end) =>
        string.Join('\n', lines)[start..end];

    /// <summary>Text on one line: each run of spaces and line ends one space, comments gone.</summary>
    internal static string Collapsed(string text) =>
        Regex.Replace(Regex.Replace(text, @"/\*.*?\*/|//[^\n]*", " ", RegexOptions.Singleline), @"\s+", " ").Trim();

    /// <summary>Whether the value is one bracket round all of it.</summary>
    private static bool Wrapped(string value) => value.StartsWith('(') && Close(value, 0) == value.Length - 1;

    /// <summary>Whether the value is one call (or a member chain ending in one): <c>f(x)</c>, <c>a.b(c)</c>.</summary>
    private static bool Call(string value)
    {
        int open = value.IndexOf('(');
        return open > 0 && Simple().IsMatch(value[..open].Trim()) && Close(value, open) == value.Length - 1;
    }

    /// <summary>Whether a use stands alone between separators (<c>(</c> or <c>,</c> or <c>=</c> before, <c>)</c> <c>,</c> <c>;</c> after), so needs no bracket.</summary>
    private static bool Alone(string code, int start, int end)
    {
        int before = start - 1;
        while (before >= 0 && char.IsWhiteSpace(code[before]))
            before--;
        int after = Skip(code, end);
        bool opens = before >= 0 && (code[before] is '(' or ',' || code[before] == '=' && (before == 0 || code[before - 1] is not ('=' or '!' or '<' or '>'))
                                     || before >= 5 && code[(before - 5)..(before + 1)] == "return");
        return opens && after < code.Length && code[after] is ')' or ',' or ';';
    }

    /// <summary>A name for a value: the type it makes (<c>Box(…)</c> → box), the member it reads (<c>a.rgb</c> → rgb); "value" otherwise.</summary>
    private static string NameFor(string value)
    {
        Match made = Regex.Match(value, @"^([A-Z]\w*)\s*\(");
        Match member = Regex.Match(value, @"\.\s*([A-Za-z_]\w*)$");
        string word = made.Success && Call(value) ? made.Groups[1].Value : member.Success ? member.Groups[1].Value : "";
        if (word.Length < 2 || SlangSyntax.IsKeyword(word) || SlangSyntax.BuiltInTypes.Contains(word))
            return "value";
        return char.ToLowerInvariant(word[0]) + word[1..];
    }

    /// <summary>Whether text has a comma outside brackets.</summary>
    internal static bool TopComma(string text)
    {
        int depth = 0;
        foreach (char c in text)
        {
            depth += c is '(' or '[' ? 1 : c is ')' or ']' ? -1 : 0;
            if (c == ',' && depth == 0)
                return true;
        }

        return false;
    }

    /// <summary>The name, with a number after it when the text already has it as a word.</summary>
    internal static string Unique(SlangNames text, string name)
    {
        string unique = name;
        for (int n = 2; text.Uses(unique).Any(u => !SlangNames.MemberAt(text.Code, u)) || SlangSyntax.IsKeyword(unique); n++)
            unique = name + n;
        return unique;
    }
}
