using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using XSlang.Frames;

namespace XSlang;

/// <summary>
/// Resolve: every name word that isn't a field, a keyword or a declaration's own name, linked (<see cref="Means"/>) to
/// what it names: the nearest declaration of that name in the scopes round it (a local only once it is declared), else the
/// top-level item of that name its file sees (<see cref="Modules"/>), its own first; before a dot, a module's alias first of
/// those. Names nothing declares (the library's, Slang's) stay unlinked, tagged <see cref="Word.Unknown"/>.
/// </summary>
internal sealed class ResolveUses : QuerySystem<Lexeme>
{
    public ResolveUses() => Filter.AllTags(Tags.Get<Word.Name>()).WithoutAnyTags(Tags.Get<Word.Member, Word.Keyword>());

    protected override void OnUpdate()
    {
        var byScope = new Dictionary<(int ScopeId, string Name), List<Entity>>();
        var topLevel = new Dictionary<string, List<Entity>>(StringComparer.Ordinal);
        var modules = new Modules(Query.Store);
        foreach (Entity decl in Query.Store.Query<Named>().Entities)
        {
            string name = decl.GetComponent<Named>().Value;
            Entity parent = decl.Parent;
            if (!parent.IsNull && parent.HasComponent<Reach>())
            {
                var key = (parent.Id, name);
                if (!byScope.TryGetValue(key, out List<Entity>? list))
                    byScope[key] = list = [];
                list.Add(decl);
            }
            if (decl.HasComponent<Parsed>() || decl.Tags.HasAny(Tags.Get<Kind.Global, Kind.Placed>()))
            {
                if (!topLevel.TryGetValue(name, out List<Entity>? list))
                    topLevel[name] = list = [];
                list.Add(decl);
            }
        }

        Dictionary<(int, int), Entity> starts = Starts(Query.Store);
        foreach (Entity word in Analysis.Each(Query))
        {
            if (word.GetIncomingLinks<Declares>().Count > 0 || NamedArguments.Is(word))
                continue;
            Token token = word.GetComponent<Lexeme>().Token;
            if (Nearest(word, token, byScope, topLevel, modules) is { IsNull: false } meant)
                word.AddComponent(new Means(meant));
            else if (Header(word, starts, byScope) is { IsNull: false } parameter)
                word.AddComponent(new Means(parameter));
            else if (IsStringLength(token.Text, topLevel))
                word.AddComponent(new Role(WordRole.Value));
            else
                word.AddTag<Word.Unknown>();
        }
    }

    /// <summary>
    /// What a word before a function or a type means of what that declares: a parameter an attribute reads
    /// (<c>[Meshlet(81, 128, tiles(c.cells))]</c>), or a type it is written over, in what it returns or conforms to.
    /// </summary>
    private static Entity Header(Entity word, Dictionary<(int FileId, int Start), Entity> starts, Dictionary<(int ScopeId, string Name), List<Entity>> byScope)
    {
        string name = word.GetComponent<Lexeme>().Token.Text;
        for (Entity at = word; !at.IsNull; at = Analysis.Beside(at, 1))
        {
            Token token = at.GetComponent<Lexeme>().Token;
            if (starts.TryGetValue((word.Parent.Id, token.Start), out Entity scope) && byScope.TryGetValue((scope.Id, name), out List<Entity>? found)
                && found.FirstOrDefault(declared => declared.Tags.HasAny(Tags.Get<Kind.Parameter, Kind.TypeParameter>())) is { IsNull: false } declared)
                return declared;
            if (token.Text is ";" or "{" or "}")
                break;
        }

        return default;
    }

    /// <summary>Every scope by its file and the offset it starts at.</summary>
    private static Dictionary<(int FileId, int Start), Entity> Starts(EntityStore store)
    {
        var starts = new Dictionary<(int, int), Entity>();
        foreach (Entity scope in store.Query<Reach>().Entities)
        {
            Entity file = scope;
            while (!file.Parent.IsNull && !file.HasComponent<SourceText>())
                file = file.Parent;
            starts.TryAdd((file.Id, scope.GetComponent<Reach>().Start), scope);
        }

        return starts;
    }

    /// <summary>Whether a name is a declared string's length: <c>StoryLength</c>, which <c>string Story = "…";</c> gives beside it.</summary>
    private static bool IsStringLength(string name, Dictionary<string, List<Entity>> topLevel) =>
        name.EndsWith("Length", StringComparison.Ordinal) && topLevel.TryGetValue(name[..^"Length".Length], out List<Entity>? found)
        && found.Exists(item => item.HasComponent<Parsed>() && item.GetComponent<Parsed>().Item is StringItem);

    private static Entity Nearest(
        Entity word, Token token,
        Dictionary<(int ScopeId, string Name), List<Entity>> byScope,
        Dictionary<string, List<Entity>> topLevel, Modules modules)
    {
        // The scopes round the word, innermost first.
        for (Entity scope = word.HasComponent<Inside>() ? word.GetComponent<Inside>().Scope : default; !scope.IsNull && scope.HasComponent<Reach>(); scope = scope.Parent)
        {
            if (byScope.TryGetValue((scope.Id, token.Text), out List<Entity>? scoped))
            {
                foreach (Entity candidate in scoped)
                {
                    if (Declared(candidate, scope, token))
                        return candidate;
                }
            }
        }

        if (!topLevel.TryGetValue(token.Text, out List<Entity>? tops))
            return default;
        bool dotted = Analysis.Beside(word, 1) is { IsNull: false } next && next.GetComponent<Lexeme>().Token.Is(".");
        Entity top = default;
        foreach (Entity candidate in tops)
        {
            if (!modules.Sees(word.Parent, candidate))
                continue;
            // An alias stands only before a dot, and there it comes first.
            if (candidate.Tags.Has<Kind.Import>())
            {
                if (dotted)
                    return candidate;
                continue;
            }

            // Its own file's, else one that is public.
            if (top.IsNull || Rank(candidate, word) > Rank(top, word))
                top = candidate;
        }

        return top;
    }

    private static int Rank(Entity candidate, Entity word) => candidate.Parent == word.Parent ? 2 : NeverFaded.Public(candidate) ? 1 : 0;

    /// <summary>Whether a declaration in <paramref name="scope"/> is there for a use at <paramref name="token"/>: a local only after it is declared.</summary>
    private static bool Declared(Entity candidate, Entity scope, Token token) =>
        !candidate.Tags.Has<Kind.Local>() || scope.Tags.Has<Scope.Struct>()
        || candidate.GetComponent<Declares>().Name.GetComponent<Lexeme>().Token.Start <= token.Start;
}

/// <summary>
/// Resolve: how each use of a declaration uses it. Set (<c>x = 2</c>, <c>s.p[k] = v</c>) is <see cref="Word.Given"/>;
/// changed (<c>x += 1</c>, <c>++x</c>, <c>x.paint(…)</c>, which may change it) is <see cref="Word.Changed"/>; anything
/// else reads it.
/// </summary>
internal sealed class ReadAccess : QuerySystem<Lexeme, Means>
{
    private static readonly string[] Changes = ["++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^="];

    protected override void OnUpdate()
    {
        foreach (Entity word in Analysis.Each(Query))
        {
            if (Use(word) is { } tag)
                word.AddTags(tag);
        }
    }

    private static Tags? Use(Entity word)
    {
        if (Text(Analysis.Beside(word, -1)) is "++" or "--")
            return Tags.Get<Word.Changed>();
        Entity next = Analysis.Beside(word, 1);
        while (true)
        {
            if (Text(next) == "[")
                next = Past(next);
            else if (Text(next) == "." && Text(Analysis.Beside(next, 1)) is { } member && member != "")
            {
                next = Analysis.Beside(next, 2);
                if (Text(next) == "(")
                    return Tags.Get<Word.Changed>();
            }
            else
                break;
        }

        return Text(next) switch
        {
            "=" => Tags.Get<Word.Given>(),
            "<<" when Text(Analysis.Beside(next, 1)) == "=" => Tags.Get<Word.Changed>(),
            ">" when Text(Analysis.Beside(next, 1)) == ">=" => Tags.Get<Word.Changed>(),
            { } kind when Array.IndexOf(Changes, kind) >= 0 => Tags.Get<Word.Changed>(),
            _ => null,
        };
    }

    /// <summary>The word past the <c>]</c> closing the <c>[</c> at <paramref name="open"/>.</summary>
    private static Entity Past(Entity open)
    {
        int depth = 0;
        for (Entity at = open; !at.IsNull; at = Analysis.Beside(at, 1))
        {
            depth += Text(at) == "[" ? 1 : Text(at) == "]" ? -1 : 0;
            if (depth == 0)
                return Analysis.Beside(at, 1);
        }

        return default;
    }

    private static string? Text(Entity word) => word.IsNull ? null : word.GetComponent<Lexeme>().Token.Text;
}
