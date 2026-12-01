using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// Scans a dependency stack's top-level declarations and rewrites its symbols and caller references to an instance prefix.
/// </summary>
internal static partial class StackDependencyRewrite
{
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "frame", "screen", "depth", "time", "copy", "launch", "import", "use",
        "void", "bool", "int", "uint", "float", "double", "half", "return", "if", "else", "for", "while", "switch", "case", "default", "break", "continue",
    };

    [GeneratedRegex(@"\b(?<name>[A-Za-z_]\w*)\b")]
    private static partial Regex Identifier();

    public static (string Prefixed, string GraphBody) PrefixDependency(string source, string prefix)
    {
        string blanked = BuildText.Blank(source);
        (HashSet<string> declared, List<(int Start, int End)> stripped, (int Start, int End)? graphInner) = ScanTopLevel(blanked);

        string graphBody = graphInner is { } g
            ? RewriteIdentifiers(source[g.Start..g.End], blanked[g.Start..g.End], declared, prefix, [])
            : "";
        string prefixed = RewriteIdentifiers(source, blanked, declared, prefix, stripped);
        return (prefixed, graphBody);
    }

    public static string RewriteCaller(string source, Dictionary<string, string> aliases, Dictionary<string, string> graphBodies)
    {
        string blanked = BuildText.Blank(source);
        List<(int Start, int End, string Replacement)> edits = [];

        foreach ((string alias, string prefix) in aliases)
        {
            string pattern = $@"\b{Regex.Escape(alias)}\s*\.\s*(?<member>[A-Za-z_]\w*)(?<call>\s*\(\s*\)\s*;)?";
            foreach (Match match in Regex.Matches(blanked, pattern))
            {
                if (PrecededByMemberOp(blanked, match.Index))
                    continue;
                string member = match.Groups["member"].Value;
                if (member is "graph" or "build" && match.Groups["call"].Success)
                {
                    string body = graphBodies.GetValueOrDefault(prefix, "");
                    edits.Add((match.Index, match.Index + match.Length, body));
                }
                else
                {
                    int end = match.Groups["member"].Index + match.Groups["member"].Length;
                    edits.Add((match.Index, end, prefix + member));
                }
            }
        }

        return edits.Count == 0 ? source : BuildText.Replaced(source, edits);
    }

    private static (HashSet<string> Declared, List<(int Start, int End)> Stripped, (int Start, int End)? GraphInner) ScanTopLevel(string blanked)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        List<(int Start, int End)> stripped = [];
        (int Start, int End)? graphInner = null;

        int i = 0, len = blanked.Length;
        while (i < len)
        {
            i = SkipWhitespaceAndDirectives(blanked, i);
            if (i >= len)
                break;

            int stmtStart = i;
            int headerStart = SkipAttributes(blanked, i);
            if (headerStart >= len)
                break;

            int depth = 0, p = headerStart;
            char terminator = '\0';
            while (p < len)
            {
                char c = blanked[p];
                if (c is '(' or '[' or '<') depth++;
                else if (c is ')' or ']' or '>') depth = Math.Max(0, depth - 1);
                else if (depth == 0 && c is ';' or '{') { terminator = c; break; }
                else if (depth == 0 && c == '=' && p + 1 < len && blanked[p + 1] == '>') { terminator = '>'; break; }
                p++;
            }

            if (terminator == '\0')
                break;

            string header = blanked[headerStart..p].Trim();
            int stmtEnd, bodyOpen = -1, bodyClose = -1;
            if (terminator == '{')
            {
                bodyOpen = p;
                bodyClose = BuildText.Matching(blanked, p);
                stmtEnd = bodyClose >= 0 ? bodyClose + 1 : len;
                int after = SkipSpaces(blanked, stmtEnd);
                if (after < len && blanked[after] == ';')
                    stmtEnd = after + 1;
            }
            else if (terminator == '>')
            {
                int semi = FindTopLevelSemicolon(blanked, p + 2);
                stmtEnd = semi >= 0 ? semi + 1 : len;
            }
            else
            {
                stmtEnd = p + 1;
            }

            if (!header.StartsWith("import ", StringComparison.Ordinal))
                ClassifyDeclaration(header, stmtStart, stmtEnd, bodyOpen, bodyClose, declared, stripped, ref graphInner);
            i = stmtEnd;
        }

        return (declared, stripped, graphInner);
    }

    private static void ClassifyDeclaration(string header, int stmtStart, int stmtEnd, int bodyOpen, int bodyClose,
        HashSet<string> declared, List<(int Start, int End)> stripped, ref (int Start, int End)? graphInner)
    {
        Match typeMatch = Regex.Match(header, @"\b(?:struct|enum|interface)\s+(?<name>[A-Za-z_]\w*)");
        if (typeMatch.Success)
        {
            AddDeclared(declared, typeMatch.Groups["name"].Value);
            return;
        }

        int eq = header.IndexOf('=');
        int paren = header.IndexOf('(');
        if (paren >= 0 && (eq < 0 || paren < eq))
        {
            string beforeParen = header[..paren].TrimEnd();
            if (beforeParen.EndsWith('>'))
            {
                int angle = beforeParen.LastIndexOf('<');
                if (angle >= 0)
                    beforeParen = beforeParen[..angle].TrimEnd();
            }
            Match fnMatch = Regex.Match(beforeParen, @"(?<name>[A-Za-z_]\w*)$");
            if (!fnMatch.Success)
                return;

            string fnName = fnMatch.Groups["name"].Value;
            if (fnName is "graph" or "build" && bodyOpen >= 0 && bodyClose > bodyOpen)
            {
                graphInner = (bodyOpen + 1, bodyClose);
                stripped.Add((stmtStart, stmtEnd));
                return;
            }

            if (fnName is "shade" or "deform")
            {
                stripped.Add((stmtStart, stmtEnd));
                return;
            }

            AddDeclared(declared, fnName);
            return;
        }

        string decl = eq >= 0 ? header[..eq].TrimEnd() : header;
        foreach (string part in decl.Split(','))
        {
            string trimmed = part.TrimEnd();
            while (trimmed.EndsWith(']'))
            {
                int open = trimmed.LastIndexOf('[');
                if (open < 0) break;
                trimmed = trimmed[..open].TrimEnd();
            }
            Match varMatch = Regex.Match(trimmed, @"(?<name>[A-Za-z_]\w*)$");
            if (varMatch.Success)
                AddDeclared(declared, varMatch.Groups["name"].Value);
        }
    }

    private static void AddDeclared(HashSet<string> declared, string name)
    {
        if (!Reserved.Contains(name))
            declared.Add(name);
    }

    private static string RewriteIdentifiers(string source, string blanked, HashSet<string> declared, string prefix, List<(int Start, int End)> stripped)
    {
        List<(int Start, int End, string Replacement)> edits = [];
        foreach ((int start, int end) in stripped)
            edits.Add((start, end, new string('\n', source.AsSpan(start, end - start).Count('\n'))));

        if (declared.Count > 0)
        {
            int bracketDepth = 0;
            bool[] inAttr = new bool[blanked.Length];
            for (int k = 0; k < blanked.Length; k++)
            {
                if (blanked[k] == '[') bracketDepth++;
                else if (blanked[k] == ']') bracketDepth = Math.Max(0, bracketDepth - 1);
                inAttr[k] = bracketDepth > 0;
            }

            foreach (Match match in Identifier().Matches(blanked))
            {
                int start = match.Index;
                if (InsideAny(start, stripped) || IsDirectiveOrImportLine(blanked, start))
                    continue;
                string token = match.Value;
                if (!declared.Contains(token) || PrecededByMemberOp(blanked, start))
                    continue;
                if (inAttr[start] && FollowedByColon(blanked, start + match.Length))
                    continue;
                edits.Add((start, start + match.Length, prefix + token));
            }
        }

        return edits.Count == 0 ? source : BuildText.Replaced(source, edits);
    }

    private static bool InsideAny(int index, List<(int Start, int End)> ranges)
    {
        foreach ((int start, int end) in ranges)
            if (index >= start && index < end)
                return true;
        return false;
    }

    private static bool IsDirectiveOrImportLine(string blanked, int index)
    {
        int lineStart = blanked.LastIndexOf('\n', Math.Max(0, index - 1)) + 1;
        int first = SkipSpaces(blanked, lineStart);
        return first < blanked.Length && (blanked[first] == '#' || blanked.AsSpan(first).StartsWith("import ", StringComparison.Ordinal));
    }

    private static bool PrecededByMemberOp(string blanked, int index)
    {
        int p = index - 1;
        while (p >= 0 && char.IsWhiteSpace(blanked[p]))
            p--;
        return p >= 0 && (blanked[p] == '.' || (blanked[p] == ':' && p > 0 && blanked[p - 1] == ':'));
    }

    private static bool FollowedByColon(string blanked, int index)
    {
        int p = index;
        while (p < blanked.Length && char.IsWhiteSpace(blanked[p]))
            p++;
        return p < blanked.Length && blanked[p] == ':' && (p + 1 >= blanked.Length || blanked[p + 1] != ':');
    }

    private static int SkipSpaces(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
            index++;
        return index;
    }

    private static int SkipWhitespaceAndDirectives(string text, int index)
    {
        while (index < text.Length)
        {
            index = SkipSpaces(text, index);
            if (index < text.Length && text[index] == '#')
            {
                int nl = text.IndexOf('\n', index);
                index = nl < 0 ? text.Length : nl + 1;
                continue;
            }
            break;
        }

        return index;
    }

    private static int SkipAttributes(string text, int index)
    {
        while (index < text.Length)
        {
            index = SkipSpaces(text, index);
            if (index >= text.Length || text[index] != '[')
                break;
            int depth = 0, p = index;
            while (p < text.Length)
            {
                if (text[p] == '[') depth++;
                else if (text[p] == ']' && --depth == 0) { p++; break; }
                p++;
            }
            if (depth != 0)
                break;
            index = p;
        }

        return index;
    }

    private static int FindTopLevelSemicolon(string text, int index)
    {
        int depth = 0;
        for (int p = index; p < text.Length; p++)
        {
            char c = text[p];
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') depth = Math.Max(0, depth - 1);
            else if (depth == 0 && c == ';') return p;
        }

        return -1;
    }
}
