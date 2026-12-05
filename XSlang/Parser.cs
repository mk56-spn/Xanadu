namespace XSlang;

/// <summary>
/// Reads XSlang files into a typed program (<see cref="XsProgram"/>): the declarations and system headers are parsed;
/// everything else is plain Slang, kept whole with its place. Grammar: <c>Docs/xslang/grammar.md</c>.
/// </summary>
public static class Parser
{
    /// <summary>The words that start an XSlang declaration at a file's top level.</summary>
    public static readonly string[] Keywords = ["list", "image", "resource", "component", "tag", "query", "system", "inbox", "outbox", "block"];

    /// <summary>The program in these files (label, text), each parsed; throws <see cref="XsError"/> at the first problem.</summary>
    public static XsProgram Parse(IEnumerable<(string Label, string Text)> files) =>
        new([.. files.Select(file => ParseFile(file.Label, file.Text))]);

    /// <summary>One file, parsed.</summary>
    public static XsFile ParseFile(string label, string text)
    {
        List<Token> tokens = Lexer.Read(text, label);
        var cursor = new Cursor(tokens, label);
        List<Item> items = [];
        while (!cursor.Done)
        {
            Token first = cursor.Peek();
            if (first.Kind == TokenKind.Directive)
            {
                cursor.Take();
                items.Add(new SlangItem(new Span(first.Start, first.End), first.Line, null));
                continue;
            }

            Item item = UniformAhead(cursor) ? Uniform(cursor)
                : first.IsWord && Array.IndexOf(Keywords, first.Text) >= 0 && cursor.Peek(1).IsWord
                ? Declaration(cursor, first.Text)
                : first.IsWord && (cursor.Peek(1).Is("(") || (cursor.Peek(1).Is(".") && cursor.Peek(2).IsWord && cursor.Peek(3).Is("(")))
                    && Array.IndexOf(Keywords, first.Text) < 0 && IsUse(cursor)
                    ? Use(cursor)
                    : Slang(cursor);
            items.Add(item);
        }

        return new XsFile(label, text, tokens, items);
    }

    private static Item Declaration(Cursor cursor, string keyword)
    {
        Token first = cursor.Take();
        Item item = keyword switch
        {
            "list" => List(cursor, first),
            "image" => Image(cursor, first),
            "resource" => Resource(cursor, first),
            "block" => Block(cursor, first),
            "component" => Component(cursor, first),
            "tag" => Tag(cursor, first),
            "query" => Query(cursor, first),
            "inbox" => Inbox(cursor, first),
            "outbox" => Outbox(cursor, first),
            _ => SystemParser.Parse(cursor, first),
        };
        return item;
    }

    private static Span Through(Cursor cursor, Token first) => new(first.Start, cursor.Tokens[cursor.At - 1].End);

    /// <summary>Whether a uniform starts here: <c>uniform</c>, after any attributes in brackets.</summary>
    private static bool UniformAhead(Cursor cursor)
    {
        int k = cursor.At;
        while (k < cursor.Tokens.Count && cursor.Tokens[k].Is("["))
        {
            int depth = 0;
            do
            {
                depth += cursor.Tokens[k].Is("[") ? 1 : cursor.Tokens[k].Is("]") ? -1 : 0;
                k++;
            }
            while (depth > 0 && k < cursor.Tokens.Count);
        }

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
        string? value = cursor.Accept("=") ? cursor.Expression() : null;
        cursor.Expect(";");
        return new UniformItem(Through(cursor, first), first.Line, attributes, type, name, value);
    }

    private static ListItem List(Cursor cursor, Token first)
    {
        string type = cursor.Type();
        string name = cursor.Name();
        cursor.Expect("[");
        string? size = null;
        if (!cursor.Accept("]"))
        {
            size = cursor.Expression();
            cursor.Expect("]");
        }

        bool kept = cursor.Accept("kept");
        bool shared = !kept && cursor.Accept("shared");
        bool host = !kept && !shared && cursor.Accept("host");
        bool cached = !kept && !shared && !host && cursor.Accept("cached");
        if (!cursor.Peek().Is(";"))
            throw cursor.Error("a list takes one of kept, shared, host or cached, then ';'");
        if (size is null && (shared || host || cached))
            throw cursor.Error("a list the host sizes is the stack's own, filled by its systems: it takes no shared, host or cached");
        cursor.Expect(";");
        return new ListItem(Through(cursor, first), first.Line, type, name, size, kept, shared, host, cached);
    }

    private static InboxItem Inbox(Cursor cursor, Token first)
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

    private static OutboxItem Outbox(Cursor cursor, Token first)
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
        return new OutboxItem(Through(cursor, first), first.Line, type, name, size, hostSized);
    }

    private static ImageItem Image(Cursor cursor, Token first)
    {
        string type = cursor.Type();
        string name = cursor.Name();
        string? width = null, height = null, scale = null, clear = null;
        if (cursor.Accept("["))
        {
            width = cursor.Expression();
            cursor.Expect(",");
            height = cursor.Expression();
            cursor.Expect("]");
        }

        ImageLife life = ImageLife.Frame;
        string? previous = null;
        bool view = false;
        string? texel = null;
        while (!cursor.Accept(";"))
        {
            Token said = cursor.Peek();
            if (cursor.Accept("cached") || cursor.Accept("kept") || cursor.Accept("shared"))
            {
                if (life != ImageLife.Frame)
                    throw cursor.Error(said, "an image is one of cached, kept or shared");
                life = said.Text switch { "cached" => ImageLife.Cached, "kept" => ImageLife.Kept, _ => ImageLife.Shared };
            }
            else if (cursor.Accept("view"))
                view = true;
            else if (cursor.Accept("precise") || cursor.Accept("compact"))
                texel = texel is null ? said.Text : throw cursor.Error(said, "an image is precise or compact, not both");
            else if (cursor.Accept("scale"))
                scale = cursor.Expression("cached", "kept", "shared", "view", "previous", "clear", "precise", "compact");
            else if (cursor.Accept("clear"))
                clear = cursor.Expression("cached", "kept", "shared", "view", "previous", "scale", "precise", "compact");
            else if (cursor.Accept("previous"))
                previous = cursor.Name();
            else
                throw cursor.Error("an image takes cached, kept, shared, view, precise, compact, scale <s>, clear <v> or previous <image>, then ';'");
        }

        if (previous is not null && (life != ImageLife.Frame || view))
            throw cursor.Error(first, "a previous image is its source's last frame, so it is nothing else");
        if (view && life != ImageLife.Frame)
            throw cursor.Error(first, "a view is the canvas drawn again each frame, so it is neither cached, kept nor shared");
        if (view && texel is not null)
            throw cursor.Error(first, "a view is the canvas's own texels, compact already");
        if (scale is not null && width is not null)
            throw cursor.Error(first, $"an image is the box's size scaled or a fixed size, not both: {name} scale s or {name}[w, h]");
        if (previous is not null && (scale is not null || width is not null))
            throw cursor.Error(first, "a previous image is its source's size");
        return new ImageItem(Through(cursor, first), first.Line, type, name, life, previous, view, scale, width, height, clear, texel);
    }

    private static BlockItem Block(Cursor cursor, Token first)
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

        bool cached = false, shared = false;
        while (!cursor.Accept(";"))
        {
            Token said = cursor.Peek();
            if (cursor.Accept("cached"))
                cached = true;
            else if (cursor.Accept("shared"))
                shared = true;
            else
                throw cursor.Error("a block takes cached or shared, then ';'");
            if (cached && shared)
                throw cursor.Error(said, "a shared block is the frame's, kept like any list; it isn't cached too");
        }

        return new BlockItem(Through(cursor, first), first.Line, type, name, sizes, cached, shared);
    }

    private static ResourceItem Resource(Cursor cursor, Token first)
    {
        string type = cursor.Type();
        string name = cursor.Name();
        bool shared = cursor.Accept("shared");
        cursor.Expect(";");
        return new ResourceItem(Through(cursor, first), first.Line, type, name, shared);
    }

    private static ComponentItem Component(Cursor cursor, Token first)
    {
        string name = cursor.Name();
        Span body = cursor.Block();
        cursor.Accept(";");
        return new ComponentItem(Through(cursor, first), first.Line, name, body);
    }

    private static TagItem Tag(Cursor cursor, Token first)
    {
        string name = cursor.Name();
        cursor.Expect(";");
        return new TagItem(Through(cursor, first), first.Line, name);
    }

    private static QueryItem Query(Cursor cursor, Token first)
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
