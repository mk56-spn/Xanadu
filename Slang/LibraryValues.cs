using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// The values a library file lets code name bare: its public globals, constants and properties outside any namespace or
/// struct, each name of a statement (<c>public static const uint AlignStart = 0, AlignEnd = 1;</c>).
/// </summary>
internal static class LibraryValues
{
    public static IEnumerable<string> In(string source)
    {
        List<XSlang.Token> tokens = Lexer.Read(source, "library", []);
        for (int k = 0; k < tokens.Count;)
        {
            // A top-level item: to its ;, or past its braces.
            int from = k, depth = 0, body = -1;
            for (; k < tokens.Count; k++)
            {
                if (depth == 0 && body < 0 && (tokens[k].Is("{") || tokens[k].Is("=>")))
                    body = k;
                depth += tokens[k].Text is "{" or "(" or "[" ? 1 : tokens[k].Text is "}" or ")" or "]" ? -1 : 0;
                if (depth == 0 && (tokens[k].Is(";") || (tokens[k].Is("}") && !(k + 1 < tokens.Count && tokens[k + 1].Is(";")))))
                    break;
            }

            int end = Math.Min(++k, tokens.Count);
            while (from < end && tokens[from].Is("["))
                from = Past(tokens, from, end);
            if (from >= end || !tokens[from].Is("public") || tokens[from + 1].Text is "struct" or "enum" or "interface" or "namespace" or "typealias" or "extension")
                continue;
            foreach (int name in Named(tokens, from, body < 0 ? end - 1 : body))
                yield return tokens[name].Text;
        }
    }

    /// <summary>The names from <paramref name="from"/> to where the statement's body or end is: each before an <c>=</c>, a <c>,</c>, an array's <c>[</c> or the end, outside brackets.</summary>
    private static IEnumerable<int> Named(List<XSlang.Token> tokens, int from, int to)
    {
        int depth = 0;
        bool given = false;
        for (int k = from + 1; k <= to && k < tokens.Count; k++)
        {
            if (depth == 0 && !given && tokens[k - 1].IsWord && (k == to || tokens[k].Text is "=" or "," or "["))
                yield return k - 1;
            if (depth == 0)
                given = tokens[k].Is("=") || (given && !tokens[k].Is(","));
            string text = tokens[k].Text;
            depth += text is "{" or "(" or "[" || (text == "<" && !given) ? 1 : text is "}" or ")" or "]" || (text == ">" && !given) ? -1 : 0;
        }
    }

    private static int Past(List<XSlang.Token> tokens, int open, int end)
    {
        int depth = 0;
        for (int k = open; k < end; k++)
        {
            depth += tokens[k].Is("[") ? 1 : tokens[k].Is("]") ? -1 : 0;
            if (depth == 0)
                return k + 1;
        }

        return end;
    }
}
