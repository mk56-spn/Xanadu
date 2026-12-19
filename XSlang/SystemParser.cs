namespace XSlang;

/// <summary>
/// A system's header and the XSlang statements in its body:
/// <c>system name [of G] [after a, b] [repeat r &lt; n] [when v] (once | each …) [in …] [out …] { … }</c> (grammar.md §3, §5).
/// <c>in</c> and <c>out</c> are only what the compiled code can't show (a draw's <c>[Depth]</c> image): the rest of what a
/// system reads and writes comes from its compiled shader.
/// </summary>
internal static class SystemParser
{
    public static SystemItem Parse(Cursor cursor, Token first, Attributes attrs, bool isPublic = false)
    {
        string name = cursor.Name();
        string? group = cursor.Accept("of") ? cursor.Name() : null;
        List<string> after = cursor.Accept("after") ? DottedNames(cursor) : [];
        Repeat? repeat = null;
        if (cursor.Accept("repeat"))
        {
            string round = cursor.Name();
            cursor.Expect("<");
            repeat = new Repeat(round, cursor.Expression("when", "launch", "once", "each", "groups"));
        }

        string? when = cursor.Accept("when") ? cursor.Expression("launch", "launched", "once", "each", "groups") : null;
        string? launchedBy = null;
        if (cursor.Accept("launched"))
        {
            cursor.Expect("by");
            launchedBy = cursor.Name();
        }

        Launcher? launch = cursor.Accept("launch") ? Launched(cursor) : null;
        Domain domain = cursor.Accept("once") ? new OnceDomain()
            : cursor.Accept("groups") ? Groups(cursor)
            : cursor.Accept("each") ? Each(cursor)
            : throw cursor.Error("a system runs once, groups, or each over something: once, groups n of k, each entity, each fragment, each row, each pixel, each meshlet or each i < n");
        if (launch is not null && domain is not MeshletDomain)
            throw cursor.Error("launch starts copies of a mesh draw: each meshlet m (…) follows it");
        List<string> reads = [], writes = [];
        bool readsBackdrop = false;
        while (true)
        {
            if (cursor.Accept("in"))
                reads.AddRange(DottedNames(cursor));
            else if (cursor.Accept("out"))
                writes.AddRange(DottedNames(cursor));
            else if (cursor.Accept("reads"))
            {
                foreach (string r in DottedNames(cursor))
                {
                    if (r == "backdrop") readsBackdrop = true;
                    else reads.Add(r);
                }
            }
            else if (cursor.Accept("writes"))
                writes.AddRange(DottedNames(cursor));
            else
                break;
        }

        int open = cursor.At;
        Span body = cursor.Block();
        List<Statement> statements = StatementScanner.Scan(cursor.Tokens, open + 1, cursor.At - 1, cursor.Label, cursor.Keywords);
        return new SystemItem(new Span(first.Start, cursor.Tokens[cursor.At - 1].End), first.Line, name, group, after, domain,
            reads, writes, body, statements, launch, repeat, when, launchedBy)
        {
            OrderDepth = attrs.Has("OrderDepth"),
            Opaque = attrs.Has("Opaque"),
            Fitted = attrs.Value("Fitted"),
            Stencil = attrs.Value("Stencil"),
            ReadsBackdrop = readsBackdrop,
            IsPublic = isPublic,
        };
    }

    /// <summary><c>Name == value</c> or <c>Name between min and max</c> after <c>where</c>.</summary>
    private static ValueFilter Where(Cursor cursor)
    {
        string name = DottedName(cursor);
        string[] stops = ["with", "without", "where", "from", "in", "out", "reads", "writes", "{"];
        if (cursor.Accept("=="))
            return new ValueFilter(name, cursor.Expression(stops));
        if (cursor.Accept("between"))
        {
            string[] rangeStops = [.. stops, "and"];
            string min = cursor.Expression(rangeStops);
            cursor.Expect("and");
            string max = cursor.Expression(stops);
            return new ValueFilter(name, null, min, max);
        }
        throw cursor.Error($"where takes {name} == value or {name} between min and max");
    }

    private static GroupsDomain Groups(Cursor cursor)
    {
        string count = cursor.Expression("of");
        cursor.Expect("of");
        string size = cursor.Expression("in", "out", "reads", "writes", "{");
        return new GroupsDomain(count, size);
    }

    /// <summary>A name, optionally dotted (<c>alias.Name</c>, or <c>block.part</c> for a block-owned image).</summary>
    private static string DottedName(Cursor cursor)
    {
        string name = cursor.Name();
        while (cursor.Accept("."))
            name += "." + cursor.Name();
        return name;
    }

    /// <summary>Comma-separated names, each optionally dotted.</summary>
    private static List<string> DottedNames(Cursor cursor)
    {
        List<string> list = [];
        do list.Add(DottedName(cursor));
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
            ValueFilter? where = null;
            while (true)
            {
                if (cursor.Accept("with"))
                    with.AddRange(DottedNames(cursor));
                else if (cursor.Accept("without"))
                    without.AddRange(DottedNames(cursor));
                else if (cursor.Accept("where"))
                {
                    if (where is not null)
                        throw cursor.Error("a system takes one where filter");
                    where = Where(cursor);
                }
                else
                    break;
            }

            string? query = cursor.Accept("from") ? cursor.Name() : null;
            return new EntityDomain(entity, columns, with, without, query, where);
        }

        if (cursor.Accept("fragment"))
        {
            string pixel = cursor.Name();
            cursor.Expect("of");
            cursor.Expect("entity");
            string entity = cursor.Name();
            List<Column> columns = cursor.Peek().Is("(") ? Columns(cursor) : [];
            List<string> with = [], without = [];
            string? into = null;
            while (true)
            {
                if (cursor.Accept("with"))
                    with.AddRange(DottedNames(cursor));
                else if (cursor.Accept("without"))
                    without.AddRange(DottedNames(cursor));
                else if (cursor.Accept("into"))
                    into = DottedName(cursor);
                else
                    break;
            }
            return new FragmentDomain(pixel, entity, columns, with, without, into);
        }

        if (cursor.Accept("row"))
        {
            string row = cursor.Name();
            List<Column> columns = Columns(cursor);
            cursor.Expect("in");
            return new RowDomain(row, columns, cursor.Name());
        }

        if (cursor.Accept("event"))
        {
            string row = cursor.Name();
            cursor.Expect("of");
            if (cursor.Peek().IsWord && ChangeEvents.KindOf(cursor.Peek().Text) is { } change)
            {
                string word = cursor.Name();
                if (!ChangeEvents.TakesSubject(change))
                    return new ChangeEventDomain(row, change);
                if (!cursor.Accept("<"))
                    throw cursor.Error($"{word} names a built-in change event and takes what it watches: write {word}<Name>");
                string subject = DottedName(cursor);
                cursor.Expect(">");
                return new ChangeEventDomain(row, change, subject);
            }
            return new EventDomain(row, DottedName(cursor));
        }

        if (cursor.Accept("relation"))
        {
            string row = cursor.Name();
            cursor.Expect("of");
            string type = DottedName(cursor);
            string? owner = null;
            if (cursor.Accept("of"))
            {
                cursor.Expect("entity");
                owner = cursor.Name();
            }
            return new RelationDomain(row, type, owner);
        }

        if (cursor.Accept("point"))
        {
            string point = cursor.Name();
            cursor.Expect("of");
            cursor.Expect("grid");
            cursor.Expect("(");
            string across = cursor.Expression(",");
            cursor.Expect(",");
            string down = cursor.Expression(")");
            cursor.Expect(")");
            cursor.Expect("of");
            cursor.Expect("entity");
            string entity = cursor.Name();
            List<Column> columns = cursor.Peek().Is("(") ? Columns(cursor) : [];
            List<string> with = [];
            while (cursor.Accept("with"))
                with.AddRange(DottedNames(cursor));
            return new PointGridDomain(point, across, down, entity, columns, with);
        }

        if (cursor.Accept("meshlet"))
        {
            string part = cursor.Name();
            cursor.Expect("(");
            string? corners = null, triangles = null, shape = null;
            if (cursor.Peek(1).Is("corners"))
            {
                corners = cursor.Expression("corners");
                cursor.Expect("corners");
                cursor.Expect(",");
                triangles = cursor.Expression("triangles", "triangle");
                if (!cursor.Accept("triangles"))
                    cursor.Expect("triangle");
                cursor.Expect(")");
            }
            else
            {
                shape = cursor.Type();
                cursor.Expect(")");
            }

            string? entity = null;
            List<Column>? columns = null;
            List<string> with = [];
            if (cursor.Accept("of"))
            {
                cursor.Expect("entity");
                entity = cursor.Name();
                columns = cursor.Peek().Is("(") ? Columns(cursor) : [];
                while (cursor.Accept("with"))
                    with.AddRange(DottedNames(cursor));
            }

            string? parts = entity is not null && cursor.Accept("parts") ? cursor.Expression("emits", "counts") : null;
            string? emits = cursor.Accept("emits") ? cursor.Type() : null;
            return new MeshletDomain(part, corners, triangles, shape, Counted(cursor), entity, columns, emits, parts, with);
        }

        if (cursor.Accept("corner"))
        {
            string corner = cursor.Name();
            cursor.Expect("<");
            string count = cursor.Expression("of");
            cursor.Expect("of");
            string type = cursor.Type();
            string primitive = cursor.Name();
            cursor.Expect("of");
            cursor.Expect("entity");
            string entity = cursor.Name();
            return new CornerDomain(corner, count, type, primitive, entity, cursor.Peek().Is("(") ? Columns(cursor) : []);
        }

        if (cursor.Accept("pixel"))
        {
            string pixel = cursor.Name();
            cursor.Expect("in");
            return new PixelDomain(pixel, cursor.Expression("in", "out", "reads", "writes", "{"));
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

        throw cursor.Error("each takes entity, row, event, relation, pixel, meshlet, point, i < n, i in n groups of k or i given by host");
    }

    private static List<Column> Columns(Cursor cursor)
    {
        cursor.Expect("(");
        List<Column> columns = [];
        do
        {
            if (cursor.Peek().Is("with") || cursor.Peek().Is("without"))
                throw cursor.Error($"tags go after the columns, outside the brackets: `entity e (in T t) {cursor.Peek().Text} Tag`, or `entity e {cursor.Peek().Text} Tag` reading none");
            Access access = cursor.Accept("inout") ? Access.InOut : cursor.Accept("out") ? Access.Out : cursor.Accept("in") ? Access.In : Access.In;
            string type = cursor.Type();
            columns.Add(new Column(access, type, cursor.Name()));
        }
        while (cursor.Accept(","));
        cursor.Expect(")");
        return columns;
    }
}
