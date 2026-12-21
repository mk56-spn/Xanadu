using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using XSlang;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Which of a package's helpers its declarations module needs (Docs/xslang/spine.md §2.1): every struct and type alias,
/// and the constants and functions the declarations name, directly or through another such helper. The rest go to the
/// package's functions module, which the plan's own passes don't import, so an edit to a constant only systems read
/// leaves those passes cached. A helper whose names can't be read is kept with the declarations.
/// </summary>
internal static partial class SpineHelperNeeds
{
    /// <summary>For each helper (by its place in <paramref name="helpers"/>), whether the declarations need it.</summary>
    public static bool[] Of(IReadOnlyList<(string? Name, string Text, bool IsType)> helpers, string declarations)
    {
        var needed = new bool[helpers.Count];
        var names = new List<string>[helpers.Count];
        for (int i = 0; i < helpers.Count; i++)
        {
            names[i] = Declared(helpers[i].Name, helpers[i].Text);
            needed[i] = names[i].Count == 0 || helpers[i].IsType && !IsConstant(helpers[i].Text);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        void Read(string text)
        {
            foreach (Match m in Word().Matches(text))
                if (seen.Add(m.Value))
                    pending.Push(m.Value);
        }
        Read(declarations);
        for (int i = 0; i < helpers.Count; i++)
            if (needed[i])
                Read(helpers[i].Text);
        var byName = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int i = 0; i < helpers.Count; i++)
            foreach (string name in names[i])
                (byName.TryGetValue(name, out List<int>? list) ? list : byName[name] = []).Add(i);
        while (pending.Count > 0)
        {
            if (!byName.TryGetValue(pending.Pop(), out List<int>? owners))
                continue;
            foreach (int i in owners.Where(i => !needed[i]))
            {
                needed[i] = true;
                Read(helpers[i].Text);
            }
        }
        return needed;
    }

    /// <summary>Whether a type helper is a constant (a value systems may read), not a struct or alias.</summary>
    private static bool IsConstant(string text)
    {
        if (TypeName().IsMatch(text))
            return false;
        List<XsToken> tokens = Lexer.Read(text, "<needs>");
        int k = 0;
        while (k < tokens.Count && tokens[k].Text is "public" or "static" or "internal")
            k++;
        return k < tokens.Count && tokens[k].Is("const");
    }

    /// <summary>The names a helper declares: its own, its types', constants' and functions'.</summary>
    private static List<string> Declared(string? name, string text)
    {
        var found = new List<string>();
        if (!string.IsNullOrEmpty(name))
            found.Add(name);
        foreach (Match m in TypeName().Matches(text))
            found.Add(m.Groups[1].Value);
        Constants(text, found);
        Functions(text, found);
        return found;
    }

    /// <summary>Every constant name declared at top level, including comma-separated declarators (<c>const uint A = 1, B = 2;</c>).</summary>
    private static void Constants(string text, List<string> found)
    {
        if (!text.Contains("const", StringComparison.Ordinal))
            return;
        List<XsToken> tokens = Lexer.Read(text, "<needs>");
        int depth = 0;
        for (int k = 0; k < tokens.Count; k++)
        {
            XsToken tok = tokens[k];
            if (tok.Is("{") || tok.Is("(") || tok.Is("["))
            {
                depth++;
                continue;
            }
            if (tok.Is("}") || tok.Is(")") || tok.Is("]"))
            {
                depth = Math.Max(0, depth - 1);
                continue;
            }
            if (depth != 0 || !tok.Is("const"))
                continue;
            int i = k + 1;
            if (i >= tokens.Count || !tokens[i].IsWord)
                continue;
            i++;
            while (i + 1 < tokens.Count && tokens[i].Is(".") && tokens[i + 1].IsWord)
                i += 2;
            if (i < tokens.Count && tokens[i].Is("<"))
            {
                int angles = 0;
                do
                {
                    angles += tokens[i].Is("<") ? 1 : tokens[i].Is(">") ? -1 : 0;
                    i++;
                } while (angles > 0 && i < tokens.Count);
            }
            while (i < tokens.Count)
            {
                if (!tokens[i].IsWord)
                    break;
                string declared = tokens[i].Text;
                if (i + 1 < tokens.Count && (tokens[i + 1].Is("=") || tokens[i + 1].Is("[") || tokens[i + 1].Is(",") || tokens[i + 1].Is(";")))
                    found.Add(declared);
                i++;
                int inner = 0;
                while (i < tokens.Count && (inner > 0 || !tokens[i].Is(",") && !tokens[i].Is(";")))
                {
                    if (tokens[i].Is("{") || tokens[i].Is("(") || tokens[i].Is("[")) inner++;
                    else if (tokens[i].Is("}") || tokens[i].Is(")") || tokens[i].Is("]")) inner = Math.Max(0, inner - 1);
                    i++;
                }
                if (i >= tokens.Count || tokens[i].Is(";"))
                    break;
                i++;
            }
            k = i;
        }
    }

    /// <summary>The top-level functions' names: on a line outside braces, the last of two or more words before <c>(</c>.</summary>
    private static void Functions(string text, List<string> found)
    {
        int depth = 0;
        foreach (string line in text.Split('\n'))
        {
            int open = line.IndexOf('(');
            if (depth == 0 && open > 0 && line.AsSpan(0, open).IndexOfAny("=;{}?:+-/") < 0)
            {
                MatchCollection words = Word().Matches(line[..open]);
                if (words.Count >= 2 && words[0].Value is not ("return" or "else" or "case" or "new")
                    && words[^1].Index + words[^1].Length == line[..open].TrimEnd().Length)
                    found.Add(words[^1].Value);
            }
            foreach (char c in line)
                depth += c == '{' ? 1 : c == '}' ? -1 : 0;
        }
    }

    [GeneratedRegex(@"[A-Za-z_]\w*")]
    private static partial Regex Word();

    [GeneratedRegex(@"\b(?:struct|typealias|enum|interface)\s+(\w+)")]
    private static partial Regex TypeName();
}
