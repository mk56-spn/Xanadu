using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using XSlang.Frames;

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
                    ? Query.Store.CreateEntity(new Lexeme(tokens[k], k), Tags.Get<Word.Name>())
                    : Query.Store.CreateEntity(new Lexeme(tokens[k], k));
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
        // Skip leading attributes ([...]) and keywords so Declares binds to the declared identifier, not an attribute or type name.
        int k = Array.BinarySearch(starts, item.At.Start);
        int depth = 0;
        for (k = k < 0 ? ~k : k; k < words.Length && starts[k] < item.At.End; k++)
        {
            Token tok = words[k].GetComponent<Lexeme>().Token;
            if (tok.Is("[")) { depth++; continue; }
            if (tok.Is("]")) { depth = Math.Max(0, depth - 1); continue; }
            if (depth > 0 || words[k].Tags.Has<Word.Keyword>())
                continue;
            if (words[k].Tags.Has<Word.Name>() && tok.Text == name)
            {
                // For typed declarations (e.g. `list Foo Foo[4];`), skip the type word if followed by another identifier.
                if (item is Declaration or UniformItem && k + 1 < words.Length && words[k + 1].Tags.Has<Word.Name>() && !words[k + 1].Tags.Has<Word.Keyword>())
                    continue;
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
        EventItem evt => evt.Name,
        RelationItem relation => relation.Name,
        TagItem tag => tag.Name,
        PrefabItem prefab => prefab.Name,
        SingletonItem singleton => singleton.Name,
        UniformItem uniform => uniform.Name,
        TextureItem texture => texture.Name,
        SoundItem sound => sound.Name,
        SceneItem scene => scene.Name,
        StringItem text => text.Name,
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
        PoolItem => Tags.Get<Kind.Pool>(),
        ModuleItem => Tags.Get<Kind.Module>(),
        ImportItem => Tags.Get<Kind.Import>(),
        ComponentItem => Tags.Get<Kind.Component>(),
        EventItem => Tags.Get<Kind.Event>(),
        RelationItem => Tags.Get<Kind.Relation>(),
        TagItem => Tags.Get<Kind.Tag>(),
        PrefabItem => Tags.Get<Kind.Prefab>(),
        SingletonItem => Tags.Get<Kind.Singleton>(),
        UniformItem => Tags.Get<Kind.Uniform>(),
        TextureItem => Tags.Get<Kind.Texture>(),
        SystemItem => Tags.Get<Kind.System>(),
        UseItem => Tags.Get<Kind.Use>(),
        BlankItem => default,
        _ => Tags.Get<Kind.Slang>(),
    };
}

/// <summary>
/// Paint: each word's <see cref="Role"/>. A keyword is one; a name is what it means (its <see cref="Means"/> target), and a
/// declaration's own name is what it declares. A value at any scope (a global, a local, a parameter, a domain's name, an
/// enum's case) is a <see cref="WordRole.Value"/>. Words neither read as keywords nor linked (the library's names, Slang's
/// own words) and fields get none: the editor colours those itself.
/// </summary>
internal sealed class PaintWords : QuerySystem<Lexeme>
{
    public PaintWords() => Filter.AllTags(Tags.Get<Word.Name>());

    protected override void OnUpdate()
    {
        HashSet<Entity> fragments = FragmentFunctions();
        foreach (Entity word in Analysis.Each(Query))
        {
            WordRole? role = word.Tags.Has<Word.Keyword>()
                ? (word.GetComponent<Lexeme>().Token.Text == "fragment" ? WordRole.Fragment : WordRole.Keyword)
                : word.HasComponent<Means>() ? RoleOf(word.GetComponent<Means>().Target, fragments)
                : word.GetIncomingLinks<Declares>() is { Count: > 0 } declared ? RoleOf(declared[0].Entity, fragments)
                : null;
            if (role is { } shown)
                word.AddComponent(new Role(shown));
        }
    }

    private HashSet<Entity> FragmentFunctions()
    {
        HashSet<Entity> found = [];
        foreach (Entity item in Analysis.Each(Query.Store.Query<Parsed>().AllTags(Tags.Get<Kind.System>())))
        {
            var system = (SystemItem)item.GetComponent<Parsed>().Item;
            if (!system.Statements.Any(statement => statement.Kind == StatementKind.Fragment))
                continue;
            Entity[] words = Analysis.Words(item.Parent);
            foreach (Statement fragment in system.Statements.Where(statement => statement.Kind == StatementKind.Fragment))
            {
                (int from, int to) = FragmentBlock(words, fragment.At.Start);
                for (int k = from; k < to; k++)
                {
                    if (words[k].HasComponent<Means>() && words[k].GetComponent<Means>().Target is var target
                        && target.Tags.Has<Kind.Slang>() && IsCalled(target))
                        found.Add(target);
                }
            }
        }

        return found;
    }

    private static (int From, int To) FragmentBlock(Entity[] words, int start)
    {
        int k = 0;
        while (k < words.Length && words[k].GetComponent<Lexeme>().Token.Start < start)
            k++;
        while (k < words.Length && !words[k].GetComponent<Lexeme>().Token.Is("{"))
            k++;
        int open = k, depth = 0;
        for (int at = k; at < words.Length; at++)
        {
            Token token = words[at].GetComponent<Lexeme>().Token;
            depth += token.Is("{") ? 1 : token.Is("}") ? -1 : 0;
            if (depth == 0)
                return (open, at);
        }

        return (open, words.Length);
    }

    private static WordRole? RoleOf(Entity item, HashSet<Entity> fragments) => item.Tags switch
    {
        var tags when tags.Has<Kind.System>() => WordRole.System,
        var tags when tags.HasAny(Tags.Get<Kind.Component, Kind.Event, Kind.Relation, Kind.Tag, Kind.Prefab>()) => WordRole.Type,
        var tags when tags.Has<Kind.Slang>() => IsStruct(item) ? WordRole.Type
            : !IsCalled(item) ? WordRole.Value
            : fragments.Contains(item) || (item.HasComponent<Named>() && item.GetComponent<Named>().Value == "shade") ? WordRole.Fragment
            : WordRole.Function,
        var tags when tags.Has<Kind.Function>() => WordRole.Function,
        var tags when tags.HasAny(Tags.Get<Kind.Use, Kind.Field>()) => null,
        _ => WordRole.Value,
    };

    /// <summary>Whether a plain Slang item is a function: its name is followed by <c>(</c>.</summary>
    private static bool IsCalled(Entity item) =>
        item.HasComponent<Declares>() && Analysis.Beside(item.GetComponent<Declares>().Name, 1) is { IsNull: false } next
        && next.GetComponent<Lexeme>().Token.Is("(");

    /// <summary>Whether a plain Slang item declares a type: its name follows <c>struct</c>, <c>enum</c> or <c>interface</c>.</summary>
    private static bool IsStruct(Entity item) =>
        item.HasComponent<Declares>() && Analysis.Beside(item.GetComponent<Declares>().Name, -1) is { IsNull: false } before
        && before.GetComponent<Lexeme>().Token.Text is "struct" or "enum" or "interface" or "extension";
}
