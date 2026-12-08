namespace XSlang;

/// <summary>
/// A system's header and the XSlang statements in its body:
/// <c>system name [of G] [after a, b] [repeat r &lt; n] [when v] (once | each …) [in …] [out …] { … }</c> (grammar.md §3, §5).
/// <c>in</c> and <c>out</c> are only what the compiled code can't show (a draw's <c>[Depth]</c> image): the rest of what a
/// system reads and writes comes from its compiled shader.
/// </summary>
internal static class SystemParser
{
    public static SystemItem Parse(Cursor cursor, Token first, Attributes said)
    {
        string name = cursor.Name();
        string? group = cursor.Accept("of") ? cursor.Name() : null;
        List<string> after = cursor.Accept("after") ? cursor.Names() : [];
        Repeat? repeat = null;
        if (cursor.Accept("repeat"))
        {
            string round = cursor.Name();
            cursor.Expect("<");
            repeat = new Repeat(round, cursor.Expression("when", "launch", "once", "each"));
        }

        string? when = cursor.Accept("when") ? cursor.Expression("launch", "launched", "once", "each") : null;
        string? launchedBy = null;
        if (cursor.Accept("launched"))
        {
            cursor.Expect("by");
            launchedBy = cursor.Name();
        }

        Launcher? launch = cursor.Accept("launch") ? Launched(cursor) : null;
        Domain domain = cursor.Accept("once") ? new OnceDomain()
            : cursor.Accept("each") ? Each(cursor)
            : throw cursor.Error("a system runs once or each over something: once, each entity, each row, each pixel, each meshlet or each i < n");
        if (launch is not null && domain is not MeshletDomain)
            throw cursor.Error("launch starts copies of a mesh draw: each meshlet m (…) follows it");
        List<string> reads = [], writes = [];
        while (true)
        {
            if (cursor.Accept("in"))
                reads.AddRange(DottedNames(cursor));
            else if (cursor.Accept("out"))
                writes.AddRange(DottedNames(cursor));
            else
                break;
        }

        int open = cursor.At;
        Span body = cursor.Block();
        List<Statement> statements = Statements(cursor.Tokens, open + 1, cursor.At - 1, cursor.Label, cursor.Keywords);
        return new SystemItem(new Span(first.Start, cursor.Tokens[cursor.At - 1].End), first.Line, name, group, after, domain,
            reads, writes, body, statements, launch, repeat, when, launchedBy)
        {
            OrderDepth = said.Has("OrderDepth"),
            Opaque = said.Has("Opaque"),
            Fitted = said.Value("Fitted"),
        };
    }

    /// <summary>Comma-separated names, each optionally <c>block.part</c> for a block-owned image (such as <c>stage.depth</c>).</summary>
    private static List<string> DottedNames(Cursor cursor)
    {
        List<string> list = [];
        do
        {
            string name = cursor.Name();
            list.Add(cursor.Accept(".") ? $"{name}.{cursor.Name()}" : name);
        }
        while (cursor.Accept(","));
        return list;
    }

    /// <summary>After a meshlet's sizes: <c>counts v</c>, the corners and triangles this copy makes; null without.</summary>
    private static string? Counted(Cursor cursor) => cursor.Accept("counts") ? cursor.Expression("in", "out") : null;

    /// <summary>After <c>launch</c>: <c>grid(w, h) [cell c] [count f(c)]</c> or <c>[row r] in rows</c>.</summary>
    private static Launcher Launched(Cursor cursor)
    {
        if (cursor.Accept("row"))
        {
            string row = cursor.Name();
            cursor.Expect("in");
            return new RowLaunch(row, cursor.Name());
        }

        if (cursor.Accept("in"))
            return new RowLaunch(null, cursor.Name());

        cursor.Expect("grid");
        cursor.Expect("(");
        string width = cursor.Expression();
        cursor.Expect(",");
        string height = cursor.Expression();
        cursor.Expect(")");
        string? cell = cursor.Accept("cell") ? cursor.Name() : null;
        string? count = cursor.Accept("count") ? cursor.Expression("each") : null;
        return new Launch(width, height, cell, count);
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

            string? query = cursor.Accept("from") ? cursor.Name() : null;
            return new EntityDomain(entity, columns, with, without, query);
        }

        if (cursor.Accept("row"))
        {
            string row = cursor.Name();
            List<Column> columns = Columns(cursor);
            cursor.Expect("in");
            return new RowDomain(row, columns, cursor.Name());
        }

        if (cursor.Accept("meshlet"))
        {
            string part = cursor.Name();
            cursor.Expect("(");
            if (cursor.Peek(1).Is("corners"))
            {
                string corners = cursor.Expression("corners");
                cursor.Expect("corners");
                cursor.Expect(",");
                string triangles = cursor.Expression("triangles", "triangle");
                if (!cursor.Accept("triangles"))
                    cursor.Expect("triangle");
                cursor.Expect(")");
                return new MeshletDomain(part, corners, triangles, null, Counted(cursor));
            }

            string shape = cursor.Type();
            cursor.Expect(")");
            return new MeshletDomain(part, null, null, shape, Counted(cursor));
        }

        if (cursor.Accept("pixel"))
        {
            string pixel = cursor.Name();
            cursor.Expect("in");
            return new PixelDomain(pixel, cursor.Name());
        }

        if (kind.IsWord && cursor.Peek(1).Is("given"))
        {
            string index = cursor.Name();
            cursor.Expect("given");
            cursor.Expect("by");
            cursor.Expect("host");
            return new HostCopiesDomain(index);
        }

        if (kind.IsWord && cursor.Peek(1).Is("in"))
        {
            string index = cursor.Name();
            cursor.Expect("in");
            string count = cursor.Expression("groups");
            cursor.Expect("groups");
            cursor.Expect("of");
            return new IndexDomain(index, count, null, cursor.Expression("in", "out"), Groups: true);
        }

        if (kind.IsWord && cursor.Peek(1).Is("<"))
        {
            string index = cursor.Name();
            cursor.Expect("<");
            string count = cursor.Expression("max", "in", "out");
            string? most = cursor.Accept("max") ? cursor.Expression("in", "out") : null;
            string? group = null;
            if (cursor.Peek().Is("in") && cursor.Peek(1).Is("groups"))
            {
                cursor.Expect("in");
                cursor.Expect("groups");
                cursor.Expect("of");
                group = cursor.Expression("in", "out");
            }

            return new IndexDomain(index, count, most, group);
        }

        throw cursor.Error("each takes entity, row, pixel, meshlet, i < n, i in n groups of k or i given by host");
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

    /// <summary>
    /// The XSlang statements between tokens <paramref name="from"/> and <paramref name="to"/>, found by their words;
    /// those words' indices go into <paramref name="keywords"/>.
    /// </summary>
    public static List<Statement> Statements(IReadOnlyList<Token> tokens, int from, int to, string label, HashSet<int> keywords)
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
            Words(tokens, statement, k, Math.Min(end, to), keywords);
        }

        return found;
    }

    /// <summary>The statement's own words between <paramref name="k"/> and <paramref name="end"/>, at its depth.</summary>
    private static void Words(IReadOnlyList<Token> tokens, StatementKind statement, int k, int end, HashSet<int> keywords)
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

    /// <summary><c>raster quad of f</c>, <c>raster item</c>, <c>raster n corners of f as list|strip</c>, <c>raster grid(c, r) of f</c>, or a meshlet's <c>raster m</c>: past its last word.</summary>
    private static int RasterEnd(IReadOnlyList<Token> tokens, int k, int to, string label) => RasterWords(tokens, k, to, label);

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
