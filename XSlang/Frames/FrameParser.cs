namespace XSlang.Frames;

/// <summary>
/// Reads a Spine file in the frame-list syntax (Docs/xslang/frame-lists.md §5): functions (lists, systems, looks and
/// helpers alike), singletons and prefabs, plus the declarations it shares with canvas stacks (components, tags, events,
/// relations, uniforms, pools, inboxes, outboxes, modules, usings). The old system syntax is an error naming what replaced it.
/// </summary>
public static class FrameParser
{
    /// <summary>One file, throwing <see cref="XsError"/> at its first problem.</summary>
    public static XsFile ParseFile(string label, string text) => ParseFile(label, text, null);

    /// <summary>
    /// One file. With <paramref name="problems"/>, an item that can't be read is a problem there and the parser goes on
    /// after it; without, the problem is thrown.
    /// </summary>
    public static XsFile ParseFile(string label, string text, List<XsError>? problems)
    {
        List<Token> tokens = Lexer.Read(text, label, problems);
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
                cursor.At = Math.Max(Parser.Recover(text, tokens, from), from + 1);
            }
        }

        return new XsFile(label, text, tokens, items);
    }

    /// <summary>What a canvas stack's top-level words are in a frame list.</summary>
    private static string? Replaced(string word) => word switch
    {
        "system" => "a system is now a function a list calls (frame-lists.md §5.1)",
        "list" => "a list of rows is now a singleton's array field (§5.4)",
        "image" or "resource" or "block" or "query" => $"'{word}' belongs to the old stack language, not the Spine",
        "use" => "a module is named with 'using engine.text as text;' (§5.1)",
        "when" => "conditions are written in a list: 'if (…) Call();' (§5.2)",
        _ => null,
    };

    /// <summary>Whether a <c>prefab</c> or a <c>singleton</c> is declared next, past attributes and <c>public</c>.</summary>
    internal static string? BundleAhead(Cursor cursor)
    {
        IReadOnlyList<Token> tokens = cursor.Tokens;
        int k = Attributes.Past(cursor, cursor.At);
        if (k < tokens.Count && tokens[k].Is("public"))
            k++;
        return k + 2 < tokens.Count && (tokens[k].Is("singleton") || tokens[k].Is("prefab")) && tokens[k + 1].IsWord && (tokens[k + 2].Is("{") || tokens[k + 2].Is(":"))
            ? tokens[k].Text : null;
    }

    private static Item Item(Cursor cursor)
    {
        Token first = cursor.Peek();
        if (first.Kind == TokenKind.Directive)
        {
            cursor.Take();
            return new SlangItem(new Span(first.Start, first.End), first.Line, null);
        }

        int k = Attributes.Past(cursor, cursor.At);
        if (k < cursor.Tokens.Count && cursor.Tokens[k].Is("public"))
            k++;
        Token word = k < cursor.Tokens.Count ? cursor.Tokens[k] : default;
        if (word.IsWord && Replaced(word.Text) is { } replaced && k + 1 < cursor.Tokens.Count && cursor.Tokens[k + 1].IsWord)
            throw cursor.Error(word, $"'{word.Text}' is a canvas stack's word: {replaced}");
        if (word.Is("when"))
            throw cursor.Error(word, $"a top-level 'when' is a canvas stack's: {Replaced("when")}");
        if (SceneBlocks.Ahead(cursor))
            return SceneBlocks.Parse(cursor);
        if (FrameStates.Ahead(cursor))
            return FrameStates.Parse(cursor);
        if (FrameActions.Ahead(cursor))
            return FrameActions.Parse(cursor);
        if (FrameMotions.Ahead(cursor))
            return FrameMotions.Parse(cursor);
        if (word.Is("singleton") || word.Is("prefab"))
            return Bundle(cursor, word.Text);
        if (word.Is("delivery"))
            return Delivery(cursor);
        if (word.Is("request"))
            return Request(cursor);
        if (DeclarationParser.UniformAhead(cursor))
            return DeclarationParser.Uniform(cursor);
        if (DeclarationParser.Ahead(cursor) is { } keyword)
            return DeclarationParser.Parse(cursor, keyword);
        if (FunctionParser.Ahead(cursor))
            return FunctionParser.Parse(cursor);
        if (first.IsWord && cursor.Peek(1).Is("(") && first.Line == cursor.Peek(1).Line)
            throw cursor.Error(first, $"'{first.Text}(…);' at the top level is a canvas stack's: a library's systems run when a list calls one of its lists (§6)");
        return Parser.Slang(cursor);
    }

    /// <summary><c>[Scratch] singleton Name [: Base] { … }</c> or <c>prefab Name [: Base] { members }</c>.</summary>
    internal static Item Bundle(Cursor cursor, string keyword)
    {
        Token first = cursor.Peek();
        List<XsAttribute> written = Attributes.Read(cursor);
        bool exported = cursor.Accept("public");
        cursor.Expect(keyword);
        string name = cursor.Name();
        string? baseName = cursor.Accept(":") ? cursor.Type() : null;
        cursor.Expect("{");
        List<SingletonField> fields = [];
        List<PrefabMember> members = [];
        List<ReactionBlock> reactions = [];
        while (!cursor.Accept("}"))
        {
            if (keyword == "prefab" && ReactionBlocks.Ahead(cursor))
            {
                reactions.Add(ReactionBlocks.Parse(cursor));
                continue;
            }
            Token at = cursor.Peek();
            string type = cursor.Type();
            if (cursor.Peek().IsWord)
                fields.Add(Field(cursor, type, at));
            else
                members.Add(Member(cursor, type, at));
        }

        cursor.Accept(";");
        var span = new Span(first.Start, cursor.Tokens[cursor.At - 1].End);
        if (keyword == "prefab")
        {
            if (fields.Count > 0)
                throw cursor.Error(first, $"prefab {name} holds components and tags, not fields: '{fields[0].Type} {fields[0].Name}' belongs in a component");
            if (written.Count > 0)
                throw cursor.Error(first, $"prefab {name} takes no attributes");
            return new PrefabItem(span, first.Line, name, baseName, members) { Exported = exported, Reactions = reactions.Count > 0 ? reactions : null };
        }

        if (fields.Count > 0 && (members.Count > 0 || baseName is not null))
            throw cursor.Error(first, $"singleton {name} holds either its own fields or, as a prefab, components and tags: not both");
        bool scratch = written.Any(a => a.Name == "Scratch");
        if (written.FirstOrDefault(a => a.Name is not ("Scratch" or "EachClock" or "Uncompared")) is { } other)
            throw cursor.Error(first, $"a singleton takes only [Scratch], [EachClock] and [Uncompared], not [{other.Name}]");
        if (scratch && fields.Count == 0)
            throw cursor.Error(first, $"[Scratch] singleton {name} is a library's working memory: it holds fields");
        if (fields.Count == 0 && written.Any(a => a.Name == "EachClock"))
            throw cursor.Error(first, $"[EachClock] singleton {name} is two rows, the steps' and the frame's: it holds fields");
        return new SingletonItem(span, first.Line, name, fields, baseName, members, scratch) { AttributeList = written, Exported = exported };
    }

    /// <summary><c>Type name [[size]] [= initial];</c>.</summary>
    private static SingletonField Field(Cursor cursor, string type, Token at)
    {
        string name = cursor.Name();
        string? size = null, initial = null;
        if (cursor.Accept("["))
        {
            size = cursor.Expression();
            cursor.Expect("]");
        }

        if (cursor.Accept("="))
        {
            if (cursor.Peek().Is("{"))
            {
                int from = cursor.At;
                cursor.Block();
                initial = cursor.Text(from, cursor.At);
            }
            else
                initial = cursor.Expression();
        }

        cursor.Expect(";");
        return new SingletonField(type, name, size, initial, at.Line);
    }

    /// <summary><c>Name;</c> or <c>Name(arguments);</c>.</summary>
    private static PrefabMember Member(Cursor cursor, string type, Token at)
    {
        List<string>? arguments = null;
        if (cursor.Accept("("))
        {
            arguments = [];
            if (!cursor.Accept(")"))
            {
                do
                    arguments.Add(cursor.Expression());
                while (cursor.Accept(","));
                cursor.Expect(")");
            }
        }

        cursor.Expect(";");
        return new PrefabMember(type, arguments, at.Line);
    }

    /// <summary><c>[public] delivery Name { Type f[Size]; … }</c>.</summary>
    private static DeliveryItem Delivery(Cursor cursor)
    {
        Token first = cursor.Peek();
        bool exported = cursor.Accept("public");
        cursor.Expect("delivery");
        string name = cursor.Name();
        List<DeliveryField> fields = DeliveryFields(cursor);
        cursor.Accept(";");
        return new DeliveryItem(new Span(first.Start, cursor.Tokens[cursor.At - 1].End), first.Line, name, fields) { Exported = exported };
    }

    /// <summary><c>[public] request Name { … } answer { … }</c>.</summary>
    private static RequestItem Request(Cursor cursor)
    {
        Token first = cursor.Peek();
        bool exported = cursor.Accept("public");
        cursor.Expect("request");
        string name = cursor.Name();
        List<DeliveryField> req = DeliveryFields(cursor);
        cursor.Expect("answer");
        List<DeliveryField> ans = DeliveryFields(cursor);
        cursor.Accept(";");
        return new RequestItem(new Span(first.Start, cursor.Tokens[cursor.At - 1].End), first.Line, name, req, ans) { Exported = exported };
    }

    private static List<DeliveryField> DeliveryFields(Cursor cursor)
    {
        cursor.Expect("{");
        List<DeliveryField> fields = [];
        while (!cursor.Accept("}"))
        {
            Token at = cursor.Peek();
            string type = cursor.Type();
            string name = cursor.Name();
            string? size = null;
            if (cursor.Accept("["))
            {
                size = cursor.Expression();
                cursor.Expect("]");
            }
            cursor.Expect(";");
            fields.Add(new DeliveryField(type, name, size, at.Line));
        }
        return fields;
    }
}
