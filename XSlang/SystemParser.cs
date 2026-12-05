namespace XSlang;

/// <summary>
/// A system's header and the XSlang statements in its body:
/// <c>system name [in G] [after a, b] (once | each …) [reads …] [writes …] { … }</c> (grammar.md §3, §5).
/// </summary>
internal static class SystemParser
{
    public static SystemItem Parse(Cursor cursor, Token first)
    {
        string name = cursor.Name();
        string? group = cursor.Accept("in") ? cursor.Name() : null;
        List<string> after = cursor.Accept("after") ? cursor.Names() : [];
        Domain domain = cursor.Accept("once") ? new OnceDomain()
            : cursor.Accept("each") ? Each(cursor)
            : cursor.Peek().Is("launch") ? throw cursor.Error("mesh draws (launch) aren't built yet: grammar.md §4, batch E")
            : throw cursor.Error("a system runs once or each over something: once, each entity, each row, each pixel or each i < n");
        List<string> reads = [], writes = [];
        while (true)
        {
            if (cursor.Accept("reads"))
                reads.AddRange(cursor.Names());
            else if (cursor.Accept("writes"))
                writes.AddRange(cursor.Names());
            else
                break;
        }

        int open = cursor.At;
        Span body = cursor.Block();
        List<Statement> statements = Statements(cursor.Tokens, open + 1, cursor.At - 1, cursor.Label);
        return new SystemItem(new Span(first.Start, cursor.Tokens[cursor.At - 1].End), first.Line, name, group, after, domain,
            reads, writes, body, statements);
    }

    private static Domain Each(Cursor cursor)
    {
        Token kind = cursor.Peek();
        if (cursor.Accept("entity"))
        {
            string entity = cursor.Name();
            List<Column> columns = cursor.Peek().Is("(") ? Columns(cursor) : [];
            List<string> with = [], without = [];
            while (true)
            {
                if (cursor.Accept("with"))
                    with.AddRange(cursor.Names());
                else if (cursor.Accept("without"))
                    without.AddRange(cursor.Names());
                else
                    break;
            }

            string? query = cursor.Accept("in") ? cursor.Name() : null;
            return new EntityDomain(entity, columns, with, without, query);
        }

        if (cursor.Accept("row"))
        {
            string row = cursor.Name();
            List<Column> columns = Columns(cursor);
            cursor.Expect("in");
            return new RowDomain(row, columns, cursor.Name());
        }

        if (cursor.Accept("pixel"))
        {
            string pixel = cursor.Name();
            cursor.Expect("in");
            return new PixelDomain(pixel, cursor.Name());
        }

        if (kind.IsWord && cursor.Peek(1).Is("<"))
        {
            string index = cursor.Name();
            cursor.Expect("<");
            string count = cursor.Expression("max", "reads", "writes");
            string? most = cursor.Accept("max") ? cursor.Expression("reads", "writes") : null;
            return new IndexDomain(index, count, most);
        }

        throw cursor.Error("each takes entity, row, pixel or i < n");
    }

    private static List<Column> Columns(Cursor cursor)
    {
        cursor.Expect("(");
        List<Column> columns = [];
        do
        {
            Access access = cursor.Accept("inout") ? Access.InOut : cursor.Accept("out") ? Access.Out : cursor.Accept("in") ? Access.In : Access.In;
            string type = cursor.Type();
            columns.Add(new Column(access, type, cursor.Name()));
        }
        while (cursor.Accept(","));
        cursor.Expect(")");
        return columns;
    }

    /// <summary>The XSlang statements between tokens <paramref name="from"/> and <paramref name="to"/>, found by their words.</summary>
    public static List<Statement> Statements(IReadOnlyList<Token> tokens, int from, int to, string label)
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
                StatementKind.Raster => RasterEnd(tokens, k, to, label),
                StatementKind.Fragment => k + 2,
                _ => Until(tokens, k, to, ";") + 1,
            };
            found.Add(new Statement(statement, new Span(token.Start, tokens[Math.Min(end, to) - 1].End), token.Line));
        }

        return found;
    }

    /// <summary>Whether the word <paramref name="word"/> comes after <paramref name="k"/> at depth 0, before the statement's <c>;</c>.</summary>
    private static bool Before(IReadOnlyList<Token> tokens, int k, int to, string word)
    {
        int at = Until(tokens, k, to, ";", word);
        return at < to && tokens[at].Is(word);
    }

    /// <summary>The first of <paramref name="stops"/> at depth 0 after <paramref name="k"/>.</summary>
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

    /// <summary><c>raster n corners of f as list|strip</c>: past its last word.</summary>
    private static int RasterEnd(IReadOnlyList<Token> tokens, int k, int to, string label)
    {
        for (int at = k + 1; at + 1 < to; at++)
        {
            if (tokens[at].Is("as"))
                return at + 2;
        }

        throw new XsError(label, tokens[k].Line, "raster says how its corners make triangles: raster n corners of f as list (or strip)");
    }
}
