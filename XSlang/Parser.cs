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
        var said = new Attributes(Attributes.Read(cursor), cursor, first);
        cursor.Expect(keyword);
        Item item = keyword switch
        {
            "list" => List(cursor, first, said),
            "image" => Image(cursor, first, said),
            "resource" => Resource(cursor, first, said),
            "block" => Block(cursor, first, said),
            "component" => Component(cursor, first, said.Allow("a component")),
            "tag" => Tag(cursor, first, said.Allow("a tag")),
            "query" => Query(cursor, first, said.Allow("a query")),
            "inbox" => Inbox(cursor, first, said.Allow("an inbox")),
            "outbox" => Outbox(cursor, first, said.Allow("an outbox", "Shared")),
            "texture" => Texture(cursor, first, said.Allow("a texture", "Layers")),
            _ => SystemParser.Parse(cursor, first, said.Allow("a system", "OrderDepth", "Opaque", "Fitted")),
        };
        return item;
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
        if (cursor.Peek().Is("="))
            throw cursor.Error($"{name} starts at a value written as an attribute: [Default(…)] uniform {type} {name};");
        cursor.Expect(";");
        return new UniformItem(Through(cursor, first), first.Line, attributes, type, name);
    }

    private static ListItem List(Cursor cursor, Token first, Attributes said)
    {
        said.Allow("a list", "Kept", "Shared", "Host", "Cached", "History")
            .One("a list is one of [Kept], [Shared], [Host], [Cached] or a [History]", "Kept", "Shared", "Host", "Cached", "History");
        string type = cursor.Type();
        string name = cursor.Name();
        if (said.Value("History") is { } previous)
        {
            if (cursor.Peek().Is("["))
                throw cursor.Error(first, $"a [History] list is its source's size: [History({previous})] list {type} {name};");
            cursor.Expect(";");
            return new ListItem(Through(cursor, first), first.Line, type, name, null, false, History: previous);
        }

        cursor.Expect("[");
        string? size = null;
        if (!cursor.Accept("]"))
        {
            size = cursor.Expression();
            cursor.Expect("]");
        }

        bool kept = said.Has("Kept"), shared = said.Has("Shared"), host = said.Has("Host"), cached = said.Has("Cached");
        if (size is null && (shared || cached))
            throw cursor.Error(first, "a list the host sizes is the stack's own: it takes no [Shared] or [Cached] ([Host] lets the host write rows too)");
        cursor.Expect(";");
        return new ListItem(Through(cursor, first), first.Line, type, name, size, kept, shared, host, cached);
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

        if (said.Has("Shared") && size is null)
            throw cursor.Error(first, $"a [Shared] outbox is the frame's, so its size is written: [Shared] outbox {type} {name}[n];");
        cursor.Expect(";");
        return new OutboxItem(Through(cursor, first), first.Line, type, name, size, hostSized, said.Has("Shared"));
    }

    private static ImageItem Image(Cursor cursor, Token first, Attributes said)
    {
        said.Allow("an image", "Cached", "Kept", "Shared", "View", "Precise", "Compact", "Scale", "Clear", "History");
        said.One("an image is one of [Cached], [Kept], [Shared] or a [History]", "Cached", "Kept", "Shared", "History");
        said.One("an image is [Precise] or [Compact], not both", "Precise", "Compact");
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
        if (previous is not null && view)
            throw cursor.Error(first, "a [History] image is its source's last frame, so it is nothing else");
        if (view && life != ImageLife.Frame)
            throw cursor.Error(first, "a [View] is the canvas drawn again each frame, so it is neither [Cached], [Kept] nor [Shared]");
        if (view && texel is not null)
            throw cursor.Error(first, "a [View] is the canvas's own texels, compact already");
        if (view && (type != "float4" || scale is not null || width is not null || clear is not null))
            throw cursor.Error(first, $"a [View] is the canvas drawn again, the screen's size, so it takes nothing else: [View] image float4 {name};");
        if (scale is not null && width is not null)
            throw cursor.Error(first, $"an image is the box's size scaled or a fixed size, not both: [Scale(s)] or {name}[w, h]");
        if (previous is not null && (scale is not null || width is not null))
            throw cursor.Error(first, "a [History] image is its source's size");
        return new ImageItem(Through(cursor, first), first.Line, type, name, life, previous, view, scale, width, height, clear, texel);
    }

    private static BlockItem Block(Cursor cursor, Token first, Attributes said)
    {
        said.Allow("a block", "Cached", "Shared").One("a [Shared] block is the frame's, kept like any list; it isn't [Cached] too", "Cached", "Shared");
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
        said.Allow("a resource", "Shared");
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
    /// or after <c>struct</c>.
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
            if (depth == 0 && (token.Is("struct") || token.Is("extension")) && cursor.Peek(1).IsWord)
                name ??= cursor.Peek(1).Text;
            cursor.Take();
            if (depth == 0 && token.Is(";"))
                break;
            depth += token.Is("(") || token.Is("[") ? 1 : token.Is(")") || token.Is("]") ? -1 : 0;
            if (token.Is("}") && depth == 0)
                throw cursor.Error(token, "this '}' closes nothing");
        }

        return new SlangItem(Through(cursor, first), first.Line, name);
    }
}
