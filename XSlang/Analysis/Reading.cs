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
                if (tokens[k].IsWord && k > 0 && (tokens[k - 1].Is(".") || tokens[k - 1].Is("->")))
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
        if ((NameOf(item) ?? (item is SlangItem ? Generic(item, words, starts) : null)) is not { } name)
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
                // An alias is the word after 'as', not the module's own of that name: using ui.menu as menu;
                if (item is ImportItem && !words[k - 1].GetComponent<Lexeme>().Token.Is("as"))
                    continue;
                // For typed declarations (e.g. `list Foo Foo[4];`), skip the type word if followed by another identifier.
                if (item is Declaration or UniformItem && k + 1 < words.Length && words[k + 1].Tags.Has<Word.Name>() && !words[k + 1].Tags.Has<Word.Keyword>())
                    continue;
                made.AddComponent(new Declares(words[k]));
                break;
            }
        }

        return made;
    }

    /// <summary>The name of a function written over types (<c>pointOn</c> in <c>float3 pointOn&lt;S : ISurface&gt;(S s)</c>), which the parser gives none; null for anything else.</summary>
    private static string? Generic(Item item, Entity[] words, int[] starts)
    {
        int k = Array.BinarySearch(starts, item.At.Start);
        string? name = null;
        for (k = k < 0 ? ~k : k; k + 1 < words.Length && starts[k + 1] < item.At.End; k++)
        {
            Token token = words[k].GetComponent<Lexeme>().Token, next = words[k + 1].GetComponent<Lexeme>().Token;
            if (token.Text is "{" or "=" or ";")
                return null;
            if (token.IsWord && next.Is("<"))
                name = token.Text;
            else if (token.Is(">") && next.Is("("))
                return name;
        }

        return null;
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
        Frames.DeliveryItem delivery => delivery.Name,
        Frames.RequestItem request => request.Name,
        UniformItem uniform => uniform.Name,
        TextureItem texture => texture.Name,
        SoundItem sound => sound.Name,
        SceneItem scene => scene.Name,
        Frames.SceneBlockItem scene => scene.Name,
        Frames.StateItem state => state.Name,
        Frames.MotionItem motion => motion.Name,
        Frames.ActionsItem actions => actions.Name,
        StringItem text => text.Name,
        SlangItem slang => slang.Name,
        ImportItem import => import.Alias,
        _ => null,
    };

    private static Tags KindOf(Item item) => item switch
    {
        ListItem => Tags.Get<Kind.List>(),
        ImageItem => Tags.Get<Kind.Image>(),
        ResourceItem => Tags.Get<Kind.Resource>(),
        InboxItem => Tags.Get<Kind.Inbox>(),
        Frames.DeliveryItem => Tags.Get<Kind.Inbox>(),
        Frames.RequestItem => Tags.Get<Kind.Outbox>(),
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
