namespace XSlang;

/// <summary>
/// Reads XSlang files into a typed program (<see cref="XsProgram"/>): the declarations and system headers are parsed;
/// everything else is plain Slang, kept whole with its place. Grammar: <c>Docs/xslang/grammar.md</c>.
/// </summary>
public static class Parser
{
    /// <summary>The words that start an XSlang declaration at a file's top level.</summary>
    public static readonly string[] Keywords = ["list", "image", "resource", "component", "event", "relation", "tag", "query", "system", "inbox", "outbox", "block", "texture", "pool", "module", "use", "sound", "string", "scene"];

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
        ParseItems(cursor, text, items, problems, outerWhen: null, inBlock: false);
        keywords?.UnionWith(cursor.Keywords);
        return new XsFile(label, text, tokens, items);
    }

    private static void ParseItems(Cursor cursor, string text, List<Item> items, List<XsError>? problems, string? outerWhen, bool inBlock)
    {
        while (!cursor.Done && !(inBlock && cursor.Peek().Is("}")))
        {
            int from = cursor.At;
            try
            {
                if (cursor.Peek().Is("when"))
                    When(cursor, text, items, problems, outerWhen);
                else
                    items.Add(outerWhen is null ? Item(cursor) : WithWhen(Item(cursor), outerWhen));
            }
            catch (XsError problem) when (problems is not null)
            {
                problems.Add(problem);
                cursor.At = Recover(text, cursor.Tokens, from);
            }
        }
    }

    /// <summary>
    /// Scoped <c>when cond { … } [else when cond2 { … }] [else { … }]</c>: flattened into the file's items with its
    /// condition attached to every system and use inside, and its header/braces recorded as <see cref="BlankItem"/>s.
    /// </summary>
    private static void When(Cursor cursor, string text, List<Item> items, List<XsError>? problems, string? outerWhen)
    {
        Token first = cursor.Expect("when");
        string condition = cursor.Expression();
        Token open = cursor.Expect("{");
        items.Add(new BlankItem(new Span(first.Start, open.End), first.Line));
        ParseItems(cursor, text, items, problems, CombineWhen(outerWhen, condition), inBlock: true);
        if (!CloseBlock(cursor, open, items, problems))
            return;

        if (!cursor.Accept("else"))
            return;
        Token elseToken = cursor.Tokens[cursor.At - 1];
        string elseWhen = CombineWhen(outerWhen, $"!({condition})");
        if (cursor.Peek().Is("when"))
        {
            items.Add(new BlankItem(new Span(elseToken.Start, elseToken.End), elseToken.Line));
            When(cursor, text, items, problems, elseWhen);
            return;
        }

        Token elseOpen = cursor.Expect("{");
        items.Add(new BlankItem(new Span(elseToken.Start, elseOpen.End), elseToken.Line));
        ParseItems(cursor, text, items, problems, elseWhen, inBlock: true);
        CloseBlock(cursor, elseOpen, items, problems);
    }

    private static bool CloseBlock(Cursor cursor, Token open, List<Item> items, List<XsError>? problems)
    {
        if (cursor.Accept("}"))
        {
            Token close = cursor.Tokens[cursor.At - 1];
            items.Add(new BlankItem(new Span(close.Start, close.End), close.Line));
            return true;
        }

        XsError problem = cursor.Error(open, "this '{' is never closed");
        if (problems is null)
            throw problem;
        problems.Add(problem);
        return false;
    }

    private static Item WithWhen(Item item, string outer) => item switch
    {
        SystemItem system => system with { When = CombineWhen(outer, system.When) },
        UseItem use => use with { When = CombineWhen(outer, use.When) },
        _ => item,
    };

    private static string CombineWhen(string? outer, string? inner) =>
        outer is null ? inner! : inner is null ? outer : $"({outer}) && ({inner})";

    private static Item Item(Cursor cursor)
    {
        Token first = cursor.Peek();
        if (first.Kind == TokenKind.Directive)
        {
            cursor.Take();
            return new SlangItem(new Span(first.Start, first.End), first.Line, null);
        }

        return DeclarationParser.UniformAhead(cursor) ? DeclarationParser.Uniform(cursor)
            : Frames.SceneBlocks.Ahead(cursor) ? Frames.SceneBlocks.Parse(cursor)
            : DeclarationParser.Ahead(cursor) is { } keyword ? DeclarationParser.Parse(cursor, keyword)
            : Frames.FrameParser.BundleAhead(cursor) is { } bundle ? Frames.FrameParser.Bundle(cursor, bundle)
            : first.IsWord && (cursor.Peek(1).Is("(") || (cursor.Peek(1).Is(".") && cursor.Peek(2).IsWord && cursor.Peek(3).Is("(")))
                && Array.IndexOf(Keywords, first.Text) < 0 && IsUse(cursor)
                ? Use(cursor)
                : Slang(cursor);
    }

    /// <summary>
    /// Where to read on after an item that failed from <paramref name="from"/>: past its <c>;</c> or its outermost block;
    /// when its block never closes, the next line that starts at the left edge (where top-level items are written).
    /// </summary>
    internal static int Recover(string text, IReadOnlyList<Token> tokens, int from)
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

    private static Span Through(Cursor cursor, Token first) => new(first.Start, cursor.Tokens[cursor.At - 1].End);

    /// <summary>Whether <c>name(…)</c> at the top level ends in <c>;</c>, <c>when</c> or <c>after</c>: a use. A function's name follows its type, so plain Slang never starts this way.</summary>
    private static bool IsUse(Cursor cursor)
    {
        int depth = 0;
        for (int k = cursor.At + (cursor.Peek(1).Is(".") ? 3 : 1); k < cursor.Tokens.Count; k++)
        {
            Token token = cursor.Tokens[k];
            depth += token.Is("(") ? 1 : token.Is(")") ? -1 : 0;
            if (depth == 0)
                return k + 1 < cursor.Tokens.Count && (cursor.Tokens[k + 1].Is(";") || cursor.Tokens[k + 1].Is("when") || cursor.Tokens[k + 1].Is("after"));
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

        List<string>? after = null;
        string? when = null;
        while (true)
        {
            if (after is null && cursor.Accept("after"))
                after = cursor.Names();
            else if (when is null && cursor.Accept("when"))
                when = cursor.Expression("after");
            else
                break;
        }

        cursor.Expect(";");
        return new UseItem(Through(cursor, first), first.Line, name, arguments, when, after);
    }

    /// <summary>
    /// Plain Slang: up to a <c>;</c> at depth 0, or a block (and a <c>;</c> right after it). An initialiser in braces
    /// (<c>= { … };</c>) is a block followed by its <c>;</c>. Its name is the word before its first <c>(</c> (a function)
    /// or after <c>struct</c>, <c>extension</c>, <c>enum</c> or <c>interface</c>.
    /// </summary>
    internal static SlangItem Slang(Cursor cursor)
    {
        Token first = cursor.Peek();
        int from = cursor.At;
        string? name = null;
        bool seenEquals = false;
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

            if (depth == 0 && token.Is("(") && name is null && !seenEquals && cursor.At > from && cursor.Peek(-1).IsWord)
                name = cursor.Peek(-1).Text;
            if (depth == 0 && (token.Is("struct") || token.Is("extension") || token.Is("enum") || token.Is("interface")) && cursor.Peek(1).IsWord)
                name ??= cursor.Peek(1).Text;
            if (token.Is("="))
                seenEquals = true;
            cursor.Take();
            if (depth == 0 && token.Is(";"))
                break;
            depth += token.Is("(") || token.Is("[") ? 1 : token.Is(")") || token.Is("]") ? -1 : 0;
            if (token.Is("}") && depth == 0)
                throw cursor.Error(token, "this '}' closes nothing");
        }

        var item = new SlangItem(Through(cursor, first), first.Line, name ?? Variable(cursor, from))
        {
            Exported = HasPublic(cursor.Tokens, from, cursor.At),
        };
        return item;
    }

    /// <summary>Whether the top-level Slang item from <paramref name="from"/> to <paramref name="to"/> starts with <c>public</c>, past attributes.</summary>
    private static bool HasPublic(IReadOnlyList<Token> tokens, int from, int to)
    {
        int k = from;
        while (k < to && tokens[k].Is("["))
        {
            int depth = 0;
            do
            {
                depth += tokens[k].Is("[") ? 1 : tokens[k].Is("]") ? -1 : 0;
                k++;
            }
            while (depth > 0 && k < to);
        }

        return k < to && tokens[k].Is("public");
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
