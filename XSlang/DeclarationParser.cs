namespace XSlang;

/// <summary>Top-level XSlang declarations and uniforms: lists, images, resources, blocks, components, tags, sounds, strings, queries, inboxes, outboxes, textures, uniforms.</summary>
internal static class DeclarationParser
{
    /// <summary>The keyword of a declaration or system starting here, after any attributes in brackets and optional <c>public</c>; null when none does.</summary>
    public static string? Ahead(Cursor cursor)
    {
        int k = Attributes.Past(cursor, cursor.At);
        bool exported = k < cursor.Tokens.Count && cursor.Tokens[k].Is("public");
        if (exported) k++;
        if (k + 1 < cursor.Tokens.Count && cursor.Tokens[k].Is("world") && cursor.Tokens[k + 1].Is("{") && !exported)
            return "world";
        if (k + 1 >= cursor.Tokens.Count || !cursor.Tokens[k].IsWord || !cursor.Tokens[k + 1].IsWord)
            return null;
        string word = cursor.Tokens[k].Text;
        if (word is "indexed" or "link")
            return k + 2 < cursor.Tokens.Count && cursor.Tokens[k + 1].Is("component") && cursor.Tokens[k + 2].IsWord ? word : null;
        if (word is "use" or "using") // 'using' is the frame lists' word (FrameParser refuses 'use'); 'using namespace x;' stays Slang
            return !exported && k + 2 < cursor.Tokens.Count && (cursor.Tokens[k + 2].Is(";") || cursor.Tokens[k + 2].Is(".") || cursor.Tokens[k + 2].Is("as")) ? word : null;
        if (word == "string") // only `string Name =`: a Slang function or field typed string stays Slang
            return k + 2 < cursor.Tokens.Count && cursor.Tokens[k + 2].Is("=") ? "string" : null;
        if (word == "module" && exported)
            return null;
        return Array.IndexOf(Parser.Keywords, word) >= 0 ? word : null;
    }

    /// <summary>Whether a uniform starts here: <c>[public] uniform</c>, after any attributes in brackets.</summary>
    public static bool UniformAhead(Cursor cursor)
    {
        int k = Attributes.Past(cursor, cursor.At);
        if (k < cursor.Tokens.Count && cursor.Tokens[k].Is("public")) k++;
        return k < cursor.Tokens.Count && cursor.Tokens[k].Is("uniform");
    }

    public static Item Parse(Cursor cursor, string keyword)
    {
        Token first = cursor.Peek();
        List<XsAttribute> written = Attributes.Read(cursor);
        var attrs = new Attributes(written);
        bool isPublic = cursor.Accept("public");
        cursor.Expect(keyword);
        Item item = keyword switch
        {
            "list" => List(cursor, first, attrs),
            "image" => Image(cursor, first, attrs),
            "resource" => Resource(cursor, first, attrs),
            "block" => Block(cursor, first, attrs),
            "pool" => Pool(cursor, first),
            "world" => World(cursor, first),
            "module" => Module(cursor, first),
            "use" or "using" => Import(cursor, first),
            "component" => Component(cursor, first, isPublic),
            "indexed" => IndexedComponent(cursor, first, isPublic, ComponentIndexKind.Value),
            "link" => IndexedComponent(cursor, first, isPublic, ComponentIndexKind.Link),
            "event" => Event(cursor, first, isPublic),
            "relation" => Relation(cursor, first, isPublic),
            "tag" => Tag(cursor, first, isPublic),
            "sound" => Sound(cursor, first),
            "scene" => Scene(cursor, first),
            "string" => Text(cursor, first),
            "query" => Query(cursor, first),
            "inbox" => Inbox(cursor, first),
            "outbox" => Outbox(cursor, first, attrs),
            "texture" => Texture(cursor, first, attrs),
            _ => SystemParser.Parse(cursor, first, attrs, isPublic),
        };
        return item with { AttributeList = written, Exported = isPublic };
    }

    public static UniformItem Uniform(Cursor cursor)
    {
        Token first = cursor.Peek();
        int from = cursor.At;
        List<XsAttribute> attrs = Attributes.Read(cursor);
        string attributes = cursor.Text(from, cursor.At);
        bool exported = cursor.Accept("public");
        cursor.Expect("uniform");
        string type = cursor.Type();
        string name = cursor.Name();
        while (!cursor.Done && !cursor.Peek().Is(";"))
            cursor.Take(); // a value written here is a lint rule's (UniformValueIsAnAttribute)
        cursor.Expect(";");
        return new UniformItem(Through(cursor, first), first.Line, attributes, type, name) { AttributeList = attrs, Exported = exported };
    }

    private static TextureItem Texture(Cursor cursor, Token first, Attributes attrs)
    {
        string name = cursor.Name();
        cursor.Expect(";");
        return new TextureItem(Through(cursor, first), first.Line, name, attrs.Has("Layers"));
    }

    private static ListItem List(Cursor cursor, Token first, Attributes attrs)
    {
        string type = cursor.Type();
        string name = cursor.Name();
        string? previous = attrs.Value("History"), size = null;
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
        return new ListItem(Through(cursor, first), first.Line, type, name, size, attrs.Has("Kept"), attrs.Has("Shared"), attrs.Has("Host"),
            attrs.Has("Cached"), previous);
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

    private static OutboxItem Outbox(Cursor cursor, Token first, Attributes attrs)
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
        return new OutboxItem(Through(cursor, first), first.Line, type, name, size, hostSized, attrs.Has("Shared"));
    }

    private static ImageItem Image(Cursor cursor, Token first, Attributes attrs)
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
        ImageLife life = attrs.Has("Cached") ? ImageLife.Cached : attrs.Has("Kept") ? ImageLife.Kept : attrs.Has("Shared") ? ImageLife.Shared : ImageLife.Frame;
        string? previous = attrs.Value("History"), scale = attrs.Value("Scale"), clear = attrs.Value("Clear");
        bool view = attrs.Has("View");
        string? texel = attrs.Has("Precise") ? "precise" : attrs.Has("Compact") ? "compact" : null;
        return new ImageItem(Through(cursor, first), first.Line, type, name, life, previous, view, scale, width, height, clear, texel, attrs.Has("Depth"));
    }

    private static BlockItem Block(Cursor cursor, Token first, Attributes attrs)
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
        return new BlockItem(Through(cursor, first), first.Line, type, name, sizes, attrs.Has("Cached"), attrs.Has("Shared"));
    }

    private static ResourceItem Resource(Cursor cursor, Token first, Attributes attrs)
    {
        string type = cursor.Type();
        string name = cursor.Name();
        cursor.Expect(";");
        return new ResourceItem(Through(cursor, first), first.Line, type, name, attrs.Has("Shared"));
    }

    private static ModuleItem Module(Cursor cursor, Token first)
    {
        string name = DottedModule(cursor);
        cursor.Expect(";");
        return new ModuleItem(Through(cursor, first), first.Line, name);
    }

    private static ImportItem Import(Cursor cursor, Token first)
    {
        string name = DottedModule(cursor);
        string? alias = cursor.Accept("as") ? cursor.Name() : null;
        cursor.Expect(";");
        return new ImportItem(Through(cursor, first), first.Line, name, alias);
    }

    private static string DottedModule(Cursor cursor)
    {
        string name = cursor.Name();
        while (cursor.Accept("."))
            name += "." + cursor.Name();
        return name;
    }

    private static PoolItem Pool(Cursor cursor, Token first)
    {
        string kindWord = cursor.Name();
        PoolKind kind = kindWord switch
        {
            "Surface" => PoolKind.Surface,
            "Buffer" => PoolKind.Buffer,
            "List" => PoolKind.List,
            _ => throw cursor.Error($"pool expects Surface, Buffer or List, got '{kindWord}'"),
        };
        string name = cursor.Name();
        string count = "1";
        if (cursor.Accept("["))
        {
            count = cursor.Expression();
            cursor.Expect("]");
        }
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        cursor.Expect("{");
        while (!cursor.Done && !cursor.Peek().Is("}"))
        {
            string key = cursor.Name();
            cursor.Expect(":");
            string val = cursor.Expression(",", "}");
            options[key] = val;
            cursor.Accept(",");
        }
        cursor.Expect("}");
        cursor.Accept(";");
        return new PoolItem(Through(cursor, first), first.Line, kind, name, count, options);
    }

    /// <summary><c>world { pool: bytes, commands: n, values: bytes, archetypes: n }</c>: the plan's world caps.</summary>
    private static WorldItem World(Cursor cursor, Token first)
    {
        var caps = new Dictionary<string, string>(StringComparer.Ordinal);
        cursor.Expect("{");
        while (!cursor.Done && !cursor.Peek().Is("}"))
        {
            string key = cursor.Name();
            if (!WorldItem.Keys.Contains(key))
                throw cursor.Error($"world takes {string.Join(", ", WorldItem.Keys)}; got '{key}'");
            cursor.Expect(":");
            caps[key] = cursor.Expression(",", "}");
            cursor.Accept(",");
        }
        cursor.Expect("}");
        cursor.Accept(";");
        return new WorldItem(Through(cursor, first), first.Line, caps);
    }

    private static ComponentItem Component(Cursor cursor, Token first, bool isPublic)
    {
        string name = cursor.Name();
        Span body = cursor.Block();
        cursor.Accept(";");
        return new ComponentItem(Through(cursor, first), first.Line, name, body, isPublic);
    }

    /// <summary><c>[public] indexed component Name { type field; }</c> or <c>[public] link component Name { Entity field; }</c>.</summary>
    private static ComponentItem IndexedComponent(Cursor cursor, Token first, bool isPublic, ComponentIndexKind kind)
    {
        cursor.Expect("component");
        string name = cursor.Name();
        Span body = cursor.Block();
        cursor.Accept(";");
        return new ComponentItem(Through(cursor, first), first.Line, name, body, isPublic, kind);
    }

    private static EventItem Event(Cursor cursor, Token first, bool isPublic)
    {
        string name = cursor.Name();
        string? capacity = null;
        if (cursor.Accept("["))
        {
            capacity = cursor.Expression();
            cursor.Expect("]");
        }

        Span body = cursor.Block();
        cursor.Accept(";");
        return new EventItem(Through(cursor, first), first.Line, name, body, isPublic, capacity);
    }

    private static RelationItem Relation(Cursor cursor, Token first, bool isPublic)
    {
        string name = cursor.Name();
        string? capacity = null;
        if (cursor.Accept("["))
        {
            capacity = cursor.Expression();
            cursor.Expect("]");
        }

        if (!cursor.Accept("by"))
            throw cursor.Error($"relation {name} names its key field: relation {name} by key {{ uint key; … }}");
        string key = cursor.Name();
        Span body = cursor.Block();
        cursor.Accept(";");
        return new RelationItem(Through(cursor, first), first.Line, name, key, body, isPublic, capacity);
    }

    private static TagItem Tag(Cursor cursor, Token first, bool isPublic)
    {
        string name = cursor.Name();
        cursor.Expect(";");
        return new TagItem(Through(cursor, first), first.Line, name, isPublic);
    }

    private static SoundItem Sound(Cursor cursor, Token first)
    {
        string name = cursor.Name();
        cursor.Expect("=");
        string file = cursor.Expression(";").Trim();
        cursor.Expect(";");
        if (file.Length < 2 || file[0] != '"' || file[^1] != '"')
            throw cursor.Error($"sound {name} names its file in quotes: sound {name} = \"Assets/Audio/….flac\";");
        return new SoundItem(Through(cursor, first), first.Line, name, file[1..^1]);
    }

    private static SceneItem Scene(Cursor cursor, Token first)
    {
        string name = cursor.Name();
        cursor.Expect("=");
        string file = cursor.Expression(";").Trim();
        cursor.Expect(";");
        if (file.Length < 2 || file[0] != '"' || file[^1] != '"' || file.Length == 2)
            throw cursor.Error($"scene {name} names its file in quotes: scene {name} = \"learn/scene\";");
        string path = file[1..^1].Replace('\\', '/').Trim('/');
        if (path.Length == 0 || path.StartsWith('/') || path.Split('/').Contains(".."))
            throw cursor.Error($"scene {name}: \"{file[1..^1]}\" isn't a path under Assets/Scenes");
        return new SceneItem(Through(cursor, first), first.Line, name, path);
    }

    /// <summary><c>string Name = "a" "b";</c>: one or more adjacent double-quoted literals, joined, as UTF-8 bytes.</summary>
    private static StringItem Text(Cursor cursor, Token first)
    {
        string name = cursor.Name();
        cursor.Expect("=");
        List<byte> bytes = [];
        do
        {
            Token literal = cursor.Peek();
            if (cursor.Done || literal.Kind != TokenKind.String || literal.Text[0] != '"')
                throw cursor.Error($"string {name} is one or more double-quoted literals: string {name} = \"…\" \"…\";");
            if (StringLiterals.Decode(literal.Text, bytes) is { } problem)
                throw cursor.Error(literal, $"string {name}: {problem}");
            cursor.Take();
        }
        while (!cursor.Peek().Is(";"));
        cursor.Expect(";");
        return new StringItem(Through(cursor, first), first.Line, name, [.. bytes]);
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

    private static Span Through(Cursor cursor, Token first) => new(first.Start, cursor.Tokens[cursor.At - 1].End);
}
