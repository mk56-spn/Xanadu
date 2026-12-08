namespace XSlang;

/// <summary>
/// Scans a system body's token range for XSlang's own statements (<c>spawn</c>, <c>add</c>, <c>remove</c>,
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

    private static void MarkWords(IReadOnlyList<Token> tokens, StatementKind statement, int k, int end, HashSet<int> keywords)
    {
        string[] words = statement switch
        {
            StatementKind.Add => ["to"],
            StatementKind.Remove => ["from"],
            StatementKind.IsNone => ["none"],
            StatementKind.Fragment => ["fragment"],
            StatementKind.Raster => ["grid", "quad", "item", "of", "corners", "as", "list", "strip"],
            StatementKind.Merge => ["into", "with", "blend", "frame"],
            _ => [],
        };
        keywords.Add(k);
        int depth = 0;
        for (int at = k + 1; at < end; at++)
        {
            Token token = tokens[at];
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

    private static int Until(IReadOnlyList<Token> tokens, int k, int to, params string[] stops)
    {
        int depth = 0;
        for (int at = k + 1; at < to; at++)
        {
            if (depth == 0 && stops.Any(tokens[at].Is))
                return at;
            depth += tokens[at].Is("(") || tokens[at].Is("[") ? 1 : tokens[at].Is(")") || tokens[at].Is("]") ? -1 : 0;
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
