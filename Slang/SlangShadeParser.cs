using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>One top-level statement parsed from a <c>shade(...)</c> body.</summary>
internal sealed record SplitStatement(
    int Index,
    string Text,
    string? DeclaredType,
    string? DeclaredName,
    string? AssignedName,
    string? AssignOp,
    string? Rhs,
    bool IsControlFlow,
    HashSet<string> Identifiers);

/// <summary>Parses a <c>float4 shade(...)</c> function's top-level statements and source locations.</summary>
internal static partial class SlangShadeParser
{
    [GeneratedRegex(@"^(?:const\s+)?([A-Za-z_]\w*)\s+([A-Za-z_]\w*)\s*=\s*(.+)$", RegexOptions.Singleline)]
    private static partial Regex DeclInit();

    [GeneratedRegex(@"^([A-Za-z_]\w*)\s*(\+=|-=|\*=|/=|=)\s*(.+)$", RegexOptions.Singleline)]
    private static partial Regex AssignStmt();

    [GeneratedRegex(@"\b[A-Za-z_]\w*\b")]
    private static partial Regex Ident();

    [GeneratedRegex(@"^(?:if|for|while|switch|else)\b")]
    private static partial Regex ControlStmt();

    public static List<SplitStatement> ParseStatements(string source, string blanked, int from, int to)
    {
        var list = new List<SplitStatement>();
        int depth = 0, start = from;
        for (int i = from; i < to; i++)
        {
            char c = blanked[i];
            if (c is '(' or '[')
                depth++;
            else if (c is ')' or ']')
                depth--;
            else if (c == '{')
                depth++;
            else if (c == '}')
            {
                depth--;
                if (depth == 0)
                {
                    AddStatement(source, blanked, start, i + 1, isControl: true, list);
                    start = i + 1;
                }
            }
            else if (c == ';' && depth == 0)
            {
                AddStatement(source, blanked, start, i + 1, isControl: false, list);
                start = i + 1;
            }
        }

        return list;
    }

    public static string BlankComments(string source)
    {
        char[] chars = source.ToCharArray();
        for (int i = 0; i < chars.Length - 1; i++)
        {
            if (chars[i] == '/' && chars[i + 1] == '/')
            {
                for (; i < chars.Length && chars[i] != '\n'; i++)
                    chars[i] = ' ';
            }
            else if (chars[i] == '/' && chars[i + 1] == '*')
            {
                chars[i] = chars[i + 1] = ' ';
                for (i += 2; i < chars.Length - 1 && !(chars[i] == '*' && chars[i + 1] == '/'); i++)
                    if (chars[i] != '\n')
                        chars[i] = ' ';
                if (i < chars.Length - 1)
                    chars[i] = chars[i + 1] = ' ';
            }
        }

        return new string(chars);
    }

    public static int MatchingBrace(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{')
                depth++;
            else if (text[i] == '}' && --depth == 0)
                return i;
        }

        return -1;
    }

    public static (int Line, int Column) LineCol(string text, int index)
    {
        int line = 1, col = 1;
        for (int i = 0; i < index && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                col = 1;
            }
            else
                col++;
        }

        return (line, col);
    }

    private static void AddStatement(string source, string blanked, int start, int end, bool isControl, List<SplitStatement> list)
    {
        string raw = blanked[start..end].Trim();
        if (raw.Length == 0)
            return;
        string code = raw.TrimEnd(';').Trim();
        string? declType = null, declName = null, assigned = null, assignOp = null, rhs = null;
        if (!isControl)
        {
            if (DeclInit().Match(code) is { Success: true } decl && decl.Groups[1].Value != "return")
            {
                declType = decl.Groups[1].Value;
                declName = decl.Groups[2].Value;
                rhs = decl.Groups[3].Value.Trim();
            }
            else if (AssignStmt().Match(code) is { Success: true } assign)
            {
                assigned = assign.Groups[1].Value;
                assignOp = assign.Groups[2].Value;
                rhs = assign.Groups[3].Value.Trim();
            }
        }

        string text = StripLeadingComments(source[start..end]).Trim();
        bool control = isControl || ControlStmt().IsMatch(code);
        var ids = new HashSet<string>(Ident().Matches(raw).Select(m => m.Value), StringComparer.Ordinal);
        if (declName is not null)
            ids.Remove(declName);
        list.Add(new SplitStatement(list.Count, text, declType, declName, assigned, assignOp, rhs, control, ids));
    }

    private static string StripLeadingComments(string slice)
    {
        int i = 0;
        while (i < slice.Length)
        {
            while (i < slice.Length && char.IsWhiteSpace(slice[i]))
                i++;
            if (i + 1 < slice.Length && slice[i] == '/' && slice[i + 1] == '/')
            {
                while (i < slice.Length && slice[i] != '\n')
                    i++;
            }
            else if (i + 1 < slice.Length && slice[i] == '/' && slice[i + 1] == '*')
            {
                int close = slice.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close >= 0 ? close + 2 : slice.Length;
            }
            else
                break;
        }

        return slice[i..];
    }
}
