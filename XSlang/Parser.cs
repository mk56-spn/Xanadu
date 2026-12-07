namespace XSlang;

/// <summary>
/// Reads XSlang files into a typed program (<see cref="XsProgram"/>): the declarations and system headers are parsed;
/// everything else is plain Slang, kept whole with its place. Grammar: <c>Docs/xslang/grammar.md</c>.
/// </summary>
public static class Parser
{
    /// <summary>The words that start an XSlang declaration at a file's top level.</summary>
    public static readonly string[] Keywords = ["list", "image", "resource", "component", "tag", "query", "system", "inbox", "outbox", "block", "texture"];

    /// <summary>The program in these files (label, text), analysed; throws <see cref="XsError"/> at its first problem.</summary>
    public static XsProgram Parse(IEnumerable<(string Label, string Text)> files) => Analysis.Of(files).Compiled;

    /// <summary>
    /// One file, parsed, throwing <see cref="XsError"/> at its first problem. The compiler reads files through
    /// <see cref="Analysis"/>, which collects every problem instead.
    /// </summary>
    public static XsFile ParseFile(string label, string text) => ParseFile(label, text, Lexer.Read(text, label), null, null);

    /// <summary>
    /// One file's items from its tokens. With <paramref name="problems"/>, an item that can't be read is a problem there
    /// and the parser goes on after it (past its <c>;</c> or its block); without, the problem is thrown.
    /// <paramref name="keywords"/> is given the indices of the tokens read as XSlang's own words.
    /// </summary>
    public static XsFile ParseFile(string label, string text, IReadOnlyList<Token> tokens, List<XsError>? problems, HashSet<int>? keywords)
    {
        var cursor = new Cursor(tokens, label);
        List<Item> items = [];
        while (!cursor.Done)
        {
            int from = cursor.At;
            try
            {
                items.Add(Item(cursor));
            }
            catch (XsError problem) when (problems is not null)
            {
                problems.Add(problem);
                cursor.At = Recover(text, tokens, from);
            }
        }

        keywords?.UnionWith(cursor.Keywords);
        return new XsFile(label, text, tokens, items);
    }

    private static Item Item(Cursor cursor)
    {
        Token first = cursor.Peek();
        if (first.Kind == TokenKind.Directive)
        {
            cursor.Take();
            return new SlangItem(new Span(first.Start, first.End), first.Line, null);
        }

        return UniformAhead(cursor) ? Uniform(cursor)
            : DeclarationAhead(cursor) is { } keyword ? Declaration(cursor, keyword)
            : first.IsWord && (cursor.Peek(1).Is("(") || (cursor.Peek(1).Is(".") && cursor.Peek(2).IsWord && cursor.Peek(3).Is("(")))
                && Array.IndexOf(Keywords, first.Text) < 0 && IsUse(cursor)
                ? Use(cursor)
                : Slang(cursor);
    }

    /// <summary>
    /// Where to read on after an item that failed from <paramref name="from"/>: past its <c>;</c> or its outermost block;
    /// when its block never closes, the next line that starts at the left edge (where top-level items are written).
    /// </summary>
    private static int Recover(string text, IReadOnlyList<Token> tokens, int from)
    {
        int depth = 0;
        for (int k = from; k < tokens.Count; k++)
        {
            depth += tokens[k].Is("{") || tokens[k].Is("(") || tokens[k].Is("[") ? 1 : tokens[k].Is("}") || tokens[k].Is(")") || tokens[k].Is("]") ? -1 : 0;
            if (depth <= 0 && (tokens[k].Is(";") || tokens[k].Is("}")))
                return k + 1 < tokens.Count && tokens[k].Is("}") && tokens[k + 1].Is(";") ? k + 2 : k + 1;
        }

        for (int k = from + 1; k < tokens.Count; k++)
        {
            if (tokens[k].Start > 0 && text[tokens[k].Start - 1] == '\n' && tokens[k].Line > tokens[from].Line)
                return k;
        }

        return tokens.Count;
    }

    /// <summary>The keyword of a declaration or system starting here, after any attributes in brackets; null when none does.</summary>
    private static string? DeclarationAhead(Cursor cursor)
    {
        int k = Attributes.Past(cursor, cursor.At);
        return k + 1 < cursor.Tokens.Count && cursor.Tokens[k].IsWord && Array.IndexOf(Keywords, cursor.Tokens[k].Text) >= 0
            && cursor.Tokens[k + 1].IsWord ? cursor.Tokens[k].Text : null;
    }

    private static Item Declaration(Cursor cursor, string keyword)
    {
        Token first = cursor.Peek();
        List<XsAttribute> written = Attributes.Read(cursor);
        var said = new Attributes(written);
        cursor.Expect(keyword);
        Item item = keyword switch
        {
            "list" => List(cursor, first, said),
            "image" => Image(cursor, first, said),
            "resource" => Resource(cursor, first, said),
            "block" => Block(cursor, first, said),
            "component" => Component(cursor, first, said),
            "tag" => Tag(cursor, first, said),
            "query" => Query(cursor, first, said),
            "inbox" => Inbox(cursor, first, said),
            "outbox" => Outbox(cursor, first, said),
            "texture" => Texture(cursor, first, said),
            _ => SystemParser.Parse(cursor, first, said),
        };
        return item with { Said = written };
    }

    private static TextureItem Texture(Cursor cursor, Token first, Attributes said)
    {
        string name = cursor.Name();
        cursor.Expect(";");
        return new TextureItem(Through(cursor, first), first.Line, name, said.Has("Layers"));
    }

    private static Span Through(Cursor cursor, Token first) => new(first.Start, cursor.Tokens[cursor.At - 1].End);

    /// <summary>Whether a uniform starts here: <c>uniform</c>, after any attributes in brackets.</summary>
    private static bool UniformAhead(Cursor cursor)
    {
        int k = Attributes.Past(cursor, cursor.At);
        return k < cursor.Tokens.Count && cursor.Tokens[k].Is("uniform");
    }

    private static UniformItem Uniform(Cursor cursor)
    {
        Token first = cursor.Peek();
        int from = cursor.At;
        while (!cursor.Peek().Is("uniform"))
            cursor.Take();
        string attributes = cursor.Text(from, cursor.At);
        cursor.Expect("uniform");
        string type = cursor.Type();
        string name = cursor.Name();
        while (!cursor.Done && !cursor.Peek().Is(";"))
            cursor.Take(); // a value written here is a lint rule's (UniformValueIsAnAttribute)
        cursor.Expect(";");
        return new UniformItem(Through(cursor, first), first.Line, attributes, type, name);
    }

    private static ListItem List(Cursor cursor, Token first, Attributes said)
    {
        string type = cursor.Type();
        string name = cursor.Name();
        string? previous = said.Value("History"), size = null;
        // A [History] list is its source's size; one written anyway is a lint rule's (HistoryListIsSourceSized).
        if (previous is null || cursor.Peek().Is("["))
        {
            cursor.Expect("[");
            if (!cursor.Accept("]"))
            {
                size = cursor.Expression();
                cursor.Expect("]");
            }
        }

        cursor.Expect(";");
        return new ListItem(Through(cursor, first), first.Line, type, name, size, said.Has("Kept"), said.Has("Shared"), said.Has("Host"),
            said.Has("Cached"), previous);
    }

    private static InboxItem Inbox(Cursor cursor, Token first, Attributes said)
    {
        string type = cursor.Type();
        string name = cursor.Name();
        string? size = null;
        if (cursor.Accept("["))
        {
            size = cursor.Expression();
            cursor.Expect("]");
        }

        cursor.Expect(";");
        return new InboxItem(Through(cursor, first), first.Line, type, name, size);
    }

    private static OutboxItem Outbox(Cursor cursor, Token first, Attributes said)
    {
        string type = cursor.Type();
        string name = cursor.Name();
        string? size = null;
        bool hostSized = false;
        if (cursor.Accept("["))
        {
            hostSized = cursor.Accept("]");
            if (!hostSized)
            {
                size = cursor.Expression();
                cursor.Expect("]");
            }
        }

        cursor.Expect(";");
        return new OutboxItem(Through(cursor, first), first.Line, type, name, size, hostSized, said.Has("Shared"));
    }

    private static ImageItem Image(Cursor cursor, Token first, Attributes said)
    {
        string type = cursor.Type();
        string name = cursor.Name();
        string? width = null, height = null;
        if (cursor.Accept("["))
        {
            width = cursor.Expression();
            cursor.Expect(",");
            height = cursor.Expression();
            cursor.Expect("]");
        }

        cursor.Expect(";");
        ImageLife life = said.Has("Cached") ? ImageLife.Cached : said.Has("Kept") ? ImageLife.Kept : said.Has("Shared") ? ImageLife.Shared : ImageLife.Frame;
        string? previous = said.Value("History"), scale = said.Value("Scale"), clear = said.Value("Clear");
        bool view = said.Has("View");
        string? texel = said.Has("Precise") ? "precise" : said.Has("Compact") ? "compact" : null;
        return new ImageItem(Through(cursor, first), first.Line, type, name, life, previous, view, scale, width, height, clear, texel, said.Has("Depth"));
    }

    private static BlockItem Block(Cursor cursor, Token first, Attributes said)
    {
        string type = cursor.Type();
        string name = cursor.Name();
        List<string> sizes = [];
        if (cursor.Accept("["))
        {
            do
                sizes.Add(cursor.Expression());
            while (cursor.Accept(","));
            cursor.Expect("]");
        }

        cursor.Expect(";");
        return new BlockItem(Through(cursor, first), first.Line, type, name, sizes, said.Has("Cached"), said.Has("Shared"));
    }

    private static ResourceItem Resource(Cursor cursor, Token first, Attributes said)
    {
        string type = cursor.Type();
        string name = cursor.Name();
        cursor.Expect(";");
        return new ResourceItem(Through(cursor, first), first.Line, type, name, said.Has("Shared"));
    }

    private static ComponentItem Component(Cursor cursor, Token first, Attributes said)
    {
        string name = cursor.Name();
        Span body = cursor.Block();
        cursor.Accept(";");
        return new ComponentItem(Through(cursor, first), first.Line, name, body);
    }

    private static TagItem Tag(Cursor cursor, Token first, Attributes said)
    {
        string name = cursor.Name();
        cursor.Expect(";");
        return new TagItem(Through(cursor, first), first.Line, name);
    }

    private static QueryItem Query(Cursor cursor, Token first, Attributes said)
    {
        string name = cursor.Name();
        cursor.Expect("=");
        cursor.Expect("entity");
        cursor.Expect("with");
        List<string> with = cursor.Names();
        cursor.Expect("max");
        string most = cursor.Expression();
        cursor.Expect(";");
        return new QueryItem(Through(cursor, first), first.Line, name, with, most);
    }

    /// <summary>Whether <c>name(…)</c> at the top level ends in <c>;</c>: a use. A function's name follows its type, so plain Slang never starts this way.</summary>
    private static bool IsUse(Cursor cursor)
    {
        int depth = 0;
        for (int k = cursor.At + (cursor.Peek(1).Is(".") ? 3 : 1); k < cursor.Tokens.Count; k++)
        {
            Token token = cursor.Tokens[k];
            depth += token.Is("(") ? 1 : token.Is(")") ? -1 : 0;
            if (depth == 0)
                return k + 1 < cursor.Tokens.Count && (cursor.Tokens[k + 1].Is(";") || cursor.Tokens[k + 1].Is("when"));
        }

        return false;
    }

    private static UseItem Use(Cursor cursor)
    {
        Token first = cursor.Peek();
        string name = cursor.Name();
        if (cursor.Accept("."))
            name += "." + cursor.Name();
        cursor.Expect("(");
        List<string> arguments = [];
        if (!cursor.Accept(")"))
        {
            do
                arguments.Add(cursor.Expression());
            while (cursor.Accept(","));
            cursor.Expect(")");
        }

        string? when = cursor.Accept("when") ? cursor.Expression() : null;
        cursor.Expect(";");
        return new UseItem(Through(cursor, first), first.Line, name, arguments, when);
    }

    /// <summary>
    /// Plain Slang: up to a <c>;</c> at depth 0, or a block (and a <c>;</c> right after it). An initialiser in braces
    /// (<c>= { … };</c>) is a block followed by its <c>;</c>. Its name is the word before its first <c>(</c> (a function)
    /// or after <c>struct</c>, <c>extension</c>, <c>enum</c> or <c>interface</c>.
    /// </summary>
    private static SlangItem Slang(Cursor cursor)
    {
        Token first = cursor.Peek();
        int from = cursor.At;
        string? name = null;
        int depth = 0;
        while (!cursor.Done)
        {
            Token token = cursor.Peek();
            if (depth == 0 && token.Is("{"))
            {
                cursor.Block();
                cursor.Accept(";");
                break;
            }

            if (depth == 0 && token.Is("(") && name is null && cursor.At > from && cursor.Peek(-1).IsWord
                && !Enumerable.Range(from, cursor.At - from).Any(k => cursor.Tokens[k].Is("=")))
                name = cursor.Peek(-1).Text;
            if (depth == 0 && (token.Is("struct") || token.Is("extension") || token.Is("enum") || token.Is("interface")) && cursor.Peek(1).IsWord)
                name ??= cursor.Peek(1).Text;
            cursor.Take();
            if (depth == 0 && token.Is(";"))
                break;
            depth += token.Is("(") || token.Is("[") ? 1 : token.Is(")") || token.Is("]") ? -1 : 0;
            if (token.Is("}") && depth == 0)
                throw cursor.Error(token, "this '}' closes nothing");
        }

        return new SlangItem(Through(cursor, first), first.Line, name ?? Variable(cursor, from));
    }

    /// <summary>
    /// The name a plain Slang statement from <paramref name="from"/> declares when it is a constant or a global
    /// (<c>static const int trail = 10;</c>): its last word before its <c>=</c>, <c>[</c> or <c>;</c>, after a type; null for
    /// an import, a module or anything else.
    /// </summary>
    private static string? Variable(Cursor cursor, int from)
    {
        if (cursor.Tokens[from].Text is "import" or "module" or "__include" or "implementing" or "using" || !cursor.Tokens[cursor.At - 1].Is(";"))
            return null;
        from = Attributes.Past(cursor, from);
        int end = from;
        while (end < cursor.At - 1 && !cursor.Tokens[end].Is("=") && !cursor.Tokens[end].Is("[") && !cursor.Tokens[end].Is(";"))
            end++;
        return end - from >= 2 && cursor.Tokens[end - 1].IsWord && cursor.Tokens[end - 2].IsWord ? cursor.Tokens[end - 1].Text : null;
    }
}
