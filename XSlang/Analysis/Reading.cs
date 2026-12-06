using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;

namespace XSlang;

/// <summary>Lex: each file's text, cut into word entities under it (its tokens, in order). Problems: an unclosed comment or string.</summary>
internal sealed class SplitWords : QuerySystem<SourceText, Label>
{
    protected override void OnUpdate()
    {
        foreach (Entity file in Analysis.Each(Query))
        {
            List<XsError> problems = [];
            List<Token> tokens = Lexer.Read(file.GetComponent<SourceText>().Value, file.GetComponent<Label>().Value, problems);
            for (int k = 0; k < tokens.Count; k++)
            {
                Entity word = tokens[k].IsWord
                    ? Query.Store.CreateEntity(new Lexeme(tokens[k]), Tags.Get<Word.Name>())
                    : Query.Store.CreateEntity(new Lexeme(tokens[k]));
                if (tokens[k].IsWord && k > 0 && tokens[k - 1].Is("."))
                    word.AddTag<Word.Member>();
                file.AddChild(word);
            }

            Analysis.Report(file, problems);
        }
    }
}

/// <summary>
/// Parse: each file's words, read into item entities under it (the words the parser read as XSlang's own tagged
/// <see cref="Word.Keyword"/>), one per top-level item, tagged by kind, its name indexed
/// (<see cref="Named"/>) and linked to the word that declares it. Problems: an item that can't be read (the parser goes on
/// after it).
/// </summary>
internal sealed class ReadItems : QuerySystem<SourceText, Label>
{
    protected override void OnUpdate()
    {
        foreach (Entity file in Analysis.Each(Query))
        {
            Entity[] words = Analysis.Words(file);
            Token[] tokens = [.. words.Select(word => word.GetComponent<Lexeme>().Token)];
            List<XsError> problems = [];
            HashSet<int> keywords = [];
            XsFile parsed = Parser.ParseFile(file.GetComponent<Label>().Value, file.GetComponent<SourceText>().Value, tokens, problems, keywords);
            foreach (int k in keywords)
                words[k].AddTag<Word.Keyword>();
            int[] starts = [.. tokens.Select(token => token.Start)];
            foreach (Item item in parsed.Items)
                file.AddChild(Make(item, words, starts));
            Analysis.Report(file, problems);
        }
    }

    private Entity Make(Item item, Entity[] words, int[] starts)
    {
        Entity made = Query.Store.CreateEntity(new Parsed(item));
        made.AddTags(KindOf(item));
        if (NameOf(item) is not { } name)
            return made;
        made.AddComponent(new Named(name));
        // The first word of that name inside the item: words are in order, so start where the item starts.
        int k = Array.BinarySearch(starts, item.At.Start);
        for (k = k < 0 ? ~k : k; k < words.Length && starts[k] < item.At.End; k++)
        {
            if (words[k].Tags.Has<Word.Name>() && words[k].GetComponent<Lexeme>().Token.Text == name)
            {
                made.AddComponent(new Declares(words[k]));
                break;
            }
        }

        return made;
    }

    private static string? NameOf(Item item) => item switch
    {
        Declaration declared => declared.Name,
        SystemItem system => system.Name,
        ComponentItem component => component.Name,
        TagItem tag => tag.Name,
        UniformItem uniform => uniform.Name,
        TextureItem texture => texture.Name,
        SlangItem slang => slang.Name,
        _ => null,
    };

    private static Tags KindOf(Item item) => item switch
    {
        ListItem => Tags.Get<Kind.List>(),
        ImageItem => Tags.Get<Kind.Image>(),
        ResourceItem => Tags.Get<Kind.Resource>(),
        InboxItem => Tags.Get<Kind.Inbox>(),
        OutboxItem => Tags.Get<Kind.Outbox>(),
        BlockItem => Tags.Get<Kind.Block>(),
        QueryItem => Tags.Get<Kind.Query>(),
        ComponentItem => Tags.Get<Kind.Component>(),
        TagItem => Tags.Get<Kind.Tag>(),
        UniformItem => Tags.Get<Kind.Uniform>(),
        TextureItem => Tags.Get<Kind.Texture>(),
        SystemItem => Tags.Get<Kind.System>(),
        UseItem => Tags.Get<Kind.Use>(),
        _ => Tags.Get<Kind.Slang>(),
    };
}

/// <summary>
/// Resolve: every name word that isn't a field and isn't a declaration's own name, linked (<see cref="Means"/>) to the
/// item of that name. Names nothing declares at the top level (locals, the library's) stay unlinked for now.
/// </summary>
internal sealed class ResolveUses : QuerySystem<Lexeme>
{
    public ResolveUses() => Filter.AllTags(Tags.Get<Word.Name>()).WithoutAnyTags(Tags.Get<Word.Member, Word.Keyword>());

    protected override void OnUpdate()
    {
        var named = Query.Store.ComponentIndex<Named, string>();
        foreach (Entity word in Analysis.Each(Query))
        {
            if (word.GetIncomingLinks<Declares>().Count > 0)
                continue;
            Entities items = named[word.GetComponent<Lexeme>().Token.Text];
            if (items.Count > 0)
                word.AddComponent(new Means(items[0]));
        }
    }
}

/// <summary>
/// Paint: each word's <see cref="Role"/>. A keyword is one; a name is what it means (its <see cref="Means"/> target), and a
/// declaration's own name is what it declares. Words neither read as keywords nor linked (locals, the library's names,
/// Slang's own words) get none: the editor colours those itself.
/// </summary>
internal sealed class PaintWords : QuerySystem<Lexeme>
{
    public PaintWords() => Filter.AllTags(Tags.Get<Word.Name>());

    protected override void OnUpdate()
    {
        foreach (Entity word in Analysis.Each(Query))
        {
            WordRole? role = word.Tags.Has<Word.Keyword>() ? WordRole.Keyword
                : word.HasComponent<Means>() ? RoleOf(word.GetComponent<Means>().Target)
                : word.GetIncomingLinks<Declares>() is { Count: > 0 } declared ? RoleOf(declared[0].Entity)
                : null;
            if (role is { } shown)
                word.AddComponent(new Role(shown));
        }
    }

    private static WordRole? RoleOf(Entity item) => item.Tags switch
    {
        var tags when tags.Has<Kind.System>() => WordRole.System,
        var tags when tags.HasAny(Tags.Get<Kind.Component, Kind.Tag>()) => WordRole.Type,
        var tags when tags.Has<Kind.Slang>() => IsStruct(item) ? WordRole.Type : WordRole.Function,
        var tags when tags.Has<Kind.Use>() => null,
        _ => WordRole.Value,
    };

    /// <summary>Whether a plain Slang item declares a type: its name follows <c>struct</c>, <c>enum</c> or <c>interface</c>.</summary>
    private static bool IsStruct(Entity item)
    {
        if (!item.HasComponent<Declares>())
            return false;
        Entity name = item.GetComponent<Declares>().Name;
        Entity[] words = Analysis.Words(item.Parent);
        int at = Array.IndexOf(words, name);
        return at > 0 && words[at - 1].GetComponent<Lexeme>().Token.Text is "struct" or "enum" or "interface" or "extension";
    }
}
