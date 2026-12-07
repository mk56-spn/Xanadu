using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using Lexed = XSlang.Token;

namespace Xanadu.Slang;

/// <summary>
/// XS012, a warning: an enum whose cases share a line, with each other or with its braces
/// (<c>enum Kind { Root, Button, Meter };</c>). Each case goes on a line of its own, so a case reads, diffs and comments
/// alone. The fix writes the body out that way, one case a line with its value, a comma after each. A body holding
/// comments is warned about but not rewritten: where they belong is the author's call.
/// </summary>
public static class SlangEnumCases
{
    /// <summary>An enum's body: its name, where its <c>enum</c> is, its braces (each an offset and a line), and each case's first and last token.</summary>
    private readonly record struct Body(string Name, int Keyword, Lexed Open, Lexed Close, List<(Lexed First, Lexed Last)> Cases);

    public static IEnumerable<SlangProblem> Check(string source)
    {
        foreach (Body body in Bodies(source))
        {
            if (!Packed(body))
                continue;
            (int line, int column) = Place(source, body.Keyword);
            yield return new SlangProblem(line + 1, column + 1,
                $"XS012 · enum {body.Name} has cases sharing a line; put each case on a line of its own",
                SlangSeverity.Warning, SlangRule.EnumCasesPacked);
        }
    }

    /// <summary>The fix for the enum whose <c>enum</c> is at a 0-based line and column, or null when it no longer offers one.</summary>
    public static SlangFix? Fix(IReadOnlyList<string> lines, int line, int column)
    {
        string source = string.Join('\n', lines);
        int at = column;
        for (int i = 0; i < line; i++)
            at += lines[i].Length + 1;
        if (Bodies(source).FirstOrDefault(found => found.Keyword == at) is not { Name: not null } body || !Packed(body))
            return null;
        string inside = source[body.Open.End..body.Close.Start];
        if (inside.Contains("//") || inside.Contains("/*"))
            return null;

        int lineStart = source.LastIndexOf('\n', Math.Max(0, body.Keyword - 1)) + 1;
        string indent = new([.. source[lineStart..body.Keyword].TakeWhile(char.IsWhiteSpace)]);
        var text = new StringBuilder("\n").Append(indent).Append("{\n");
        foreach ((Lexed first, Lexed last) in body.Cases)
            text.Append(indent).Append("    ").Append(source[first.Start..last.End]).Append(",\n");
        text.Append(indent).Append('}');

        // From the end of the name or base type before the brace, so "enum Kind : uint {" loses its trailing space too.
        int from = body.Open.Start;
        while (from > 0 && char.IsWhiteSpace(source[from - 1]))
            from--;
        (int fromLine, int fromColumn) = Place(source, from);
        (int toLine, int toColumn) = Place(source, body.Close.End);
        return new SlangFix("one case a line", [new SlangEdit(fromLine, fromColumn, toColumn, text.ToString(), toLine)]);
    }

    /// <summary>Whether any case shares its line with another case or with a brace.</summary>
    private static bool Packed(Body body)
    {
        HashSet<int> taken = [];
        foreach ((Lexed first, Lexed last) in body.Cases)
        {
            for (int line = first.Line; line <= last.Line; line++)
            {
                if (!taken.Add(line))
                    return true;
            }
        }

        return taken.Contains(body.Open.Line) || taken.Contains(body.Close.Line);
    }

    /// <summary>Every enum's body in the text, its cases split at the commas at its top.</summary>
    private static IEnumerable<Body> Bodies(string source)
    {
        List<Lexed> tokens = Lexer.Read(source, "lint", []);
        for (int k = 0; k + 1 < tokens.Count; k++)
        {
            if (!tokens[k].Is("enum") || !tokens[k + 1].IsWord)
                continue;
            int open = k + 2;
            while (open < tokens.Count && !tokens[open].Is("{") && !tokens[open].Is(";"))
                open++;
            if (open >= tokens.Count || !tokens[open].Is("{"))
                continue;

            List<(Lexed, Lexed)> cases = [];
            int depth = 0, first = -1, close = -1;
            for (int j = open; j < tokens.Count && close < 0; j++)
            {
                Lexed token = tokens[j];
                depth += token.Is("{") || token.Is("(") || token.Is("[") ? 1 : token.Is("}") || token.Is(")") || token.Is("]") ? -1 : 0;
                bool ends = depth == 0 || (depth == 1 && token.Is(","));
                if (ends && first >= 0)
                {
                    cases.Add((tokens[first], tokens[j - 1]));
                    first = -1;
                }
                else if (!ends && j > open && first < 0)
                    first = j;
                if (depth == 0)
                    close = j;
            }

            if (close >= 0)
                yield return new Body(tokens[k + 1].Text, tokens[k].Start, tokens[open], tokens[close], cases);
        }
    }

    private static (int Line, int Column) Place(string source, int at)
    {
        int line = 0, start = 0;
        for (int i = 0; i < at; i++)
        {
            if (source[i] == '\n')
            {
                line++;
                start = i + 1;
            }
        }

        return (line, at - start);
    }
}
