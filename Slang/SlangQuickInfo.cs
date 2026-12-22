using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>What a declaration says of itself, for a box over a name that leads to it: its signature, as written, and its <c>///</c> comment.</summary>
public static class SlangQuickInfo
{
    /// <summary>The longest type shown with its fields; a longer one ends at its name.</summary>
    private const int MostBody = 120;

    /// <summary>The declaration whose name is at a place of <paramref name="text"/>; null when the text has no such line.</summary>
    public static Completion? Of(string text, int line, int column)
    {
        int start = 0;
        for (int k = 0; k < line; k++)
        {
            start = text.IndexOf('\n', start) + 1;
            if (start == 0)
                return null;
        }

        int lineEnd = text.IndexOf('\n', start) is var end and >= 0 ? end : text.Length;
        int name = start + column;
        if (name >= lineEnd)
            return null;
        List<XSlang.Token> tokens = Lexer.Read(text, "", []);
        int at = tokens.FindIndex(token => token.Start == name);
        if (at < 0)
            return null;

        // From the statement's start on, or after the bracket or comma a parameter follows.
        int from = at, to = at, depth = 0;
        while (from > 0 && !(tokens[from - 1].Text is ";" or "{" or "}" or "(" or "," or "]"))
            from--;
        bool type = false;
        for (int k = from; k < at; k++)
            type |= tokens[k].Text is "struct" or "component" or "event" or "relation" or "enum" or "singleton" or "interface";
        for (; to + 1 < tokens.Count; to++)
        {
            string next = tokens[to + 1].Text;
            if (depth == 0 && next is ";" or "{" or "}" or "=" or "=>" or "," or ")")
                break;
            depth += next is "(" or "[" or "<" ? 1 : next is ")" or "]" or ">" ? -1 : 0;
        }

        string signature = Flat(text[tokens[from].Start..tokens[to].End]);
        if (type && to + 1 < tokens.Count && tokens[to + 1].Is("{") && tokens.FindIndex(to + 1, token => token.Is("}")) is var close and >= 0
            && Flat(string.Concat(tokens.Skip(to + 1).Take(close - to).Select(token => token.Text is ";" or "}" ? token.Text + " " : token.Is("{") ? " { " : Spaced(token, text)))) is { Length: <= MostBody } body)
            signature += " " + body;
        return new Completion(text[name..tokens[at].End], CompletionKind.Snippet, signature, Doc: SlangCompletions.DocAbove(text, start));
    }

    private static string Spaced(XSlang.Token token, string text) => token.End < text.Length && text[token.End] == ' ' ? token.Text + " " : token.Text;

    private static string Flat(string text) => string.Join(' ', text.Split((char[]?)null, System.StringSplitOptions.RemoveEmptyEntries));
}
