namespace XSlang;

/// <summary>Steps over a text's words that need no parse, so they work on a line that is half written: brackets, statements, expressions.</summary>
internal sealed class TokenSteps(Token[] tokens)
{
    /// <summary>The word starting the expression that ends at <paramref name="end"/>: <c>a</c> in <c>a.b(c)[2]</c>.</summary>
    public int StartOf(int end)
    {
        int at = end;
        while (true)
        {
            while (Is(at, ")") || Is(at, "]"))
                at = Opening(at) - 1;
            if (Is(at, ">") && Opening(at, "<", ">") is > 0 and var open)
                at = open - 1;
            if (!IsDot(at - 1) || at < 2)
                return Math.Max(at, 0);
            at -= 2;
        }
    }

    /// <summary>The bracket the one at <paramref name="close"/> closes; -1 when none does.</summary>
    public int Opening(int close)
    {
        int depth = 0;
        for (int k = close; k >= 0; k--)
        {
            if (tokens[k].Kind != TokenKind.Punct)
                continue;
            depth += tokens[k].Text is ")" or "]" or "}" ? 1 : tokens[k].Text is "(" or "[" or "{" ? -1 : 0;
            if (depth == 0)
                return k;
        }

        return -1;
    }

    /// <summary>The <c>&lt;</c> a type's <c>&gt;</c> closes; -1 when something no type holds comes first.</summary>
    public int Opening(int close, string open, string shut)
    {
        int depth = 0;
        for (int k = close; k >= 0; k--)
        {
            depth += Is(k, shut) ? 1 : Is(k, open) ? -1 : 0;
            if (depth == 0)
                return k;
            if (!tokens[k].IsWord && tokens[k].Text is not ("." or "," or "*" or "<" or ">"))
                return -1;
        }

        return -1;
    }

    /// <summary>The first word of the statement <paramref name="p"/> is in.</summary>
    public int Statement(int p)
    {
        int at = p;
        while (at >= 0 && !(tokens[at].Text is ";" or "{" or "}" or "(" or "["))
            at = Is(at, ")") || Is(at, "]") ? Math.Max(Opening(at), 0) - 1 : at - 1;
        return at + 1;
    }

    /// <summary>Whether the statement at <paramref name="p"/> has had its <c>=</c>: what follows is a value.</summary>
    public bool Given(int p) => Statement(p) is var from && Enumerable.Range(from, p - from + 1).Any(k => Is(k, "="));

    public int Closing(int open)
    {
        int depth = 0;
        for (int k = open; k < tokens.Length; k++)
        {
            depth += Is(k, "(") || Is(k, "[") || Is(k, "{") ? 1 : Is(k, ")") || Is(k, "]") || Is(k, "}") ? -1 : 0;
            if (depth == 0)
                return k;
        }

        return -1;
    }

    /// <summary>Whether a <c>[</c> starts an attribute: nothing it could index is before it.</summary>
    public bool IsAttribute(int open) => open == 0 || Is(open - 1, ";") || Is(open - 1, "{") || Is(open - 1, "}")
        || (Is(open - 1, "]") && Opening(open - 1) is >= 0 and var before && IsAttribute(before));

    /// <summary>Whether a <c>&gt;</c> closes a type's <c>&lt;</c> (<c>FrameSlice&lt;Row&gt;</c>), not a comparison.</summary>
    public bool ClosesType(int p) => Opening(p, "<", ">") is > 0 and var open && tokens[open - 1].IsWord && tokens[open - 1].End == tokens[open].Start;

    /// <summary>Whether a word leads to a member: of a value, through a pointer, or of an enum.</summary>
    public bool IsDot(int k) => Is(k, ".") || Is(k, "->") || Is(k, "::");

    /// <summary>Where what is being declared at <paramref name="p"/> starts, brackets still open looked out of: <c>b = a</c> in <c>float a = 1, b = a</c>.</summary>
    public int Declarator(int p)
    {
        int at = p, comma = -1;
        for (; at >= 0 && !(tokens[at].Text is ";" or "{" or "}"); at--)
        {
            if (Is(at, ")") || Is(at, "]"))
                at = Math.Max(Opening(at), 0);
            else if (Is(at, "(") || Is(at, "["))
                comma = -1;
            else if (Is(at, ",") && comma < 0)
                comma = at;
        }

        return comma >= 0 ? comma : at + 1;
    }

    public bool Is(int k, string text) => k >= 0 && k < tokens.Length && tokens[k].Is(text);
}
