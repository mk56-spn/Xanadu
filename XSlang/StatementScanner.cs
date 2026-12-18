namespace XSlang;

/// <summary>
/// Scans a system body's token range for XSlang's own statements (<c>spawn</c>, <c>add</c>, <c>remove</c> (and the
/// entity tree's <c>add child … to … [at …]</c>, <c>remove child … from …</c>),
/// <c>despawn</c>, <c>is none</c>, <c>raster</c>, <c>each fragment</c>, <c>merge</c>) and marks their keywords.
/// </summary>
internal static class StatementScanner
{
    public static List<Statement> Scan(IReadOnlyList<Token> tokens, int from, int to, string label, HashSet<int> keywords)
    {
        List<Statement> found = [];
        for (int k = from; k < to; k++)
        {
            Token token = tokens[k];
            if (!token.IsWord || (k > from && tokens[k - 1].Is(".")))
                continue;
            StatementKind? kind = token.Text switch
            {
                "spawn" => StatementKind.Spawn,
                "add" when Before(tokens, k, to, "to") => StatementKind.Add,
                "remove" when Before(tokens, k, to, "from") => StatementKind.Remove,
                "despawn" => StatementKind.Despawn,
                "is" when k + 1 < to && tokens[k + 1].Is("none") => StatementKind.IsNone,
                "raster" => StatementKind.Raster,
                "each" when k + 1 < to && tokens[k + 1].Is("fragment") => StatementKind.Fragment,
                "merge" => StatementKind.Merge,
                "emit" when k + 2 < to && tokens[k + 1].IsWord && tokens[k + 2].Is("(") => StatementKind.Emit,
                _ => null,
            };
            if (kind is not { } statement)
                continue;
            int end = statement switch
            {
                StatementKind.IsNone => k + 2,
                StatementKind.Spawn => Until(tokens, k, to, ";", ")", ","),
                StatementKind.Raster => RasterWords(tokens, k, to, label),
                StatementKind.Fragment => k + 2,
                _ => Until(tokens, k, to, ";") + 1,
            };
            found.Add(new Statement(statement, new Span(token.Start, tokens[Math.Min(end, to) - 1].End), token.Line));
            MarkWords(tokens, statement, k, Math.Min(end, to), keywords);
        }

        return found;
    }

    private static readonly string[] AddWords = ["to"];
    private static readonly string[] RemoveWords = ["from"];
    private static readonly string[] IsNoneWords = ["none"];
    private static readonly string[] FragmentWords = ["fragment"];
    private static readonly string[] RasterKeywords = ["grid", "quad", "item", "of", "corners", "as", "list", "strip"];
    private static readonly string[] MergeWords = ["into", "with", "blend", "frame"];

    private static void MarkWords(IReadOnlyList<Token> tokens, StatementKind statement, int k, int end, HashSet<int> keywords)
    {
        string[] words = statement switch
        {
            StatementKind.Add => AddWords,
            StatementKind.Remove => RemoveWords,
            StatementKind.IsNone => IsNoneWords,
            StatementKind.Fragment => FragmentWords,
            StatementKind.Raster => RasterKeywords,
            StatementKind.Merge => MergeWords,
            _ => [],
        };
        keywords.Add(k);
        // The entity tree's `add child c to p [at i];` and `remove child c from p;`.
        bool child = statement is StatementKind.Add or StatementKind.Remove && k + 1 < end && tokens[k + 1].Is("child");
        if (child)
            keywords.Add(k + 1);
        int depth = 0;
        for (int at = k + 1; at < end; at++)
        {
            Token token = tokens[at];
            if (child && depth == 0 && token.Is("at") && !(at + 1 < end && tokens[at + 1].Is("<")))
                keywords.Add(at);
            if (depth == 0 && token.IsWord && Array.IndexOf(words, token.Text) >= 0
                && !(token.Text == "frame" && !tokens[at - 1].Is("into"))
                && !(token.Text == "item" && !(at == k + 1 && end == k + 2))
                && !(token.Text == "quad" && at != k + 1))
                keywords.Add(at);
            depth += token.Is("(") || token.Is("[") ? 1 : token.Is(")") || token.Is("]") ? -1 : 0;
        }
    }

    private static bool Before(IReadOnlyList<Token> tokens, int k, int to, string word)
    {
        int at = Until(tokens, k, to, ";", word);
        return at < to && tokens[at].Is(word);
    }

    private static int Until(IReadOnlyList<Token> tokens, int k, int to, params ReadOnlySpan<string> stops)
    {
        int depth = 0;
        for (int at = k + 1; at < to; at++)
        {
            Token tok = tokens[at];
            if (depth == 0)
            {
                for (int s = 0; s < stops.Length; s++)
                {
                    if (tok.Is(stops[s]))
                        return at;
                }
            }
            if (tok.Kind == TokenKind.Punct)
                depth += tok.Text is "(" or "[" ? 1 : tok.Text is ")" or "]" ? -1 : 0;
        }

        return to;
    }

    private static int RasterWords(IReadOnlyList<Token> tokens, int k, int to, string label)
    {
        if (k + 1 < to && tokens[k + 1].Is("grid"))
        {
            for (int at = k + 2; at + 1 < to; at++)
            {
                if (tokens[at].Is("of"))
                    return at + 2;
            }
        }

        if (k + 3 < to && tokens[k + 1].Is("quad") && tokens[k + 2].Is("of"))
            return k + 4;
        if (k + 2 <= to && tokens[k + 1].IsWord && !(k + 2 < to && tokens[k + 2].Is("corners")))
            return k + 2;
        for (int at = k + 1; at + 1 < to; at++)
        {
            if (tokens[at].Is("as"))
                return at + 2;
        }

        throw new XsError(label, tokens[k].Line, "raster says how its corners make triangles: raster quad of f, raster item, raster n corners of f as list (or strip) or raster grid(c, r) of f");
    }
}
