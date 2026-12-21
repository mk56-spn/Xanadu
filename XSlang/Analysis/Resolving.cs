using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using XSlang.Frames;

namespace XSlang;

/// <summary>
/// Resolve: every name word that isn't a field, a keyword or a declaration's own name, linked (<see cref="Means"/>) to
/// what it names: the nearest declaration of that name in the scopes round it (a local only once it is declared), else the
/// stack's top-level item of that name, its own file's first. Names nothing declares (the library's, Slang's) stay unlinked.
/// </summary>
internal sealed class ResolveUses : QuerySystem<Lexeme>
{
    public ResolveUses() => Filter.AllTags(Tags.Get<Word.Name>()).WithoutAnyTags(Tags.Get<Word.Member, Word.Keyword>());

    protected override void OnUpdate()
    {
        var byScope = new Dictionary<(int ScopeId, string Name), List<Entity>>();
        var topLevel = new Dictionary<string, List<Entity>>(StringComparer.Ordinal);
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
            if (decl.HasComponent<Parsed>())
            {
                if (!topLevel.TryGetValue(name, out List<Entity>? list))
                    topLevel[name] = list = [];
                list.Add(decl);
            }
        }

        foreach (Entity word in Analysis.Each(Query))
        {
            if (word.GetIncomingLinks<Declares>().Count > 0)
                continue;
            Token token = word.GetComponent<Lexeme>().Token;
            if (Nearest(word, token, byScope, topLevel) is { IsNull: false } meant)
                word.AddComponent(new Means(meant));
        }
    }

    private static Entity Nearest(
        Entity word, Token token,
        Dictionary<(int ScopeId, string Name), List<Entity>> byScope,
        Dictionary<string, List<Entity>> topLevel)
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
        Entity top = default;
        foreach (Entity candidate in tops)
        {
            if (candidate.Parent == word.Parent)
                return candidate;
            top = top.IsNull ? candidate : top;
        }

        return top;
    }

    /// <summary>Whether a declaration in <paramref name="scope"/> is there for a use at <paramref name="token"/>: a local only after it is declared.</summary>
    private static bool Declared(Entity candidate, Entity scope, Token token) =>
        !candidate.Tags.Has<Kind.Local>() || scope.Tags.Has<Scope.Struct>()
        || candidate.GetComponent<Declares>().Name.GetComponent<Lexeme>().Token.Start <= token.Start;
}

/// <summary>
/// Resolve: every field or method after a dot linked to its declaration in the struct its receiver is: <c>s.light</c>, with
/// <c>s</c> a <c>State</c>, means <c>State</c>'s <c>light</c>. A receiver whose type isn't known (a call's result, the host's
/// <c>state</c>) means the stack's member of that name, when one of its structs has one; a known type that isn't one of
/// the stack's (<c>p.x</c> on a <c>float2</c>) means nothing.
/// </summary>
internal sealed class ResolveMembers : QuerySystem<Lexeme>
{
    public ResolveMembers() => Filter.AllTags(Tags.Get<Word.Member>());

    protected override void OnUpdate()
    {
        var named = Query.Store.ComponentIndex<Named, string>();
        // In order, so a.b.c finds b before c needs it.
        foreach (Entity word in Analysis.Each(Query).OrderBy(word => word.Id))
        {
            string name = word.GetComponent<Lexeme>().Token.Text;
            Entities candidates = named[name];
            if (candidates.Count == 0)
                continue;
            Entity receiver = Receiver(word);
            Entity meant = Body(receiver) is { IsNull: false } body ? MemberOf(body, name, named)
                : TypeOf(receiver) is { } type ? MemberOf(Struct(named[type]), name, named)
                : candidates.FirstOrDefault(candidate => candidate.Parent.Tags.Has<Scope.Struct>());
            if (!meant.IsNull)
                word.AddComponent(new Means(meant));
        }
    }

    /// <summary>The word whose value is before the dot: <c>s</c> in <c>s.light</c> and in <c>s.lights[k].on</c>; null for a call's result.</summary>
    private static Entity Receiver(Entity member)
    {
        Entity before = Analysis.Beside(member, -2);
        if (before.IsNull || !Analysis.Beside(member, -1).GetComponent<Lexeme>().Token.Is("."))
            return default;
        int depth = 0;
        while (!before.IsNull && before.GetComponent<Lexeme>().Token is { } token && (depth > 0 || token.Is("]")))
        {
            depth += token.Is("]") ? 1 : token.Is("[") ? -1 : 0;
            before = Analysis.Beside(before, -1);
        }

        return !before.IsNull && before.HasComponent<Means>() ? before : default;
    }

    /// <summary>The body of the type a receiver names itself (<c>Kind</c> in <c>Kind.Meter</c>); null when it names a value.</summary>
    private static Entity Body(Entity receiver) => receiver.IsNull ? default
        : receiver.GetComponent<Means>().Target.ChildEntities.FirstOrDefault(child => child.Tags.Has<Scope.Struct>());

    /// <summary>The type of what a receiver names, as written; null when it isn't known.</summary>
    private static string? TypeOf(Entity receiver)
    {
        if (receiver.IsNull)
            return null;
        Entity meant = receiver.GetComponent<Means>().Target;
        return meant.HasComponent<TypeName>() ? meant.GetComponent<TypeName>().Value
            : meant.HasComponent<Parsed>() ? meant.GetComponent<Parsed>().Item switch
            {
                Declaration declared => declared.Type,
                UniformItem uniform => uniform.Type,
                _ => null,
            }
            : null;
    }

    /// <summary>The body of the stack's struct or component of that name; null when the stack has none.</summary>
    private static Entity Struct(Entities named)
    {
        foreach (Entity item in named)
        {
            if (!item.HasComponent<Parsed>())
                continue;
            foreach (Entity child in item.ChildEntities)
            {
                if (child.Tags.Has<Scope.Struct>())
                    return child;
            }
        }

        return default;
    }

    /// <summary>
    /// A type's member of that name; of a prefab or a singleton built as one, its own part or a field of the first component of
    /// it that has one, its base's after its own (Docs/xslang/frame-lists.md §5.1).
    /// </summary>
    private static Entity MemberOf(Entity body, string name, ComponentIndex<Named, string> named, int depth = 0)
    {
        Entity own = Member(body, name);
        if (body.IsNull || !own.IsNull || depth > MaxBases)
            return own;
        (IReadOnlyList<PrefabMember> members, string? from) = body.Parent.HasComponent<Parsed>() ? body.Parent.GetComponent<Parsed>().Item switch
        {
            PrefabItem prefab => (prefab.Members, prefab.Base),
            SingletonItem singleton => (singleton.Members, singleton.Base),
            _ => ([], null),
        } : ([], null);
        foreach (string type in members.Select(m => m.Type).Append(from).OfType<string>().Select(t => t[(t.LastIndexOf('.') + 1)..]))
        {
            if (type == name && named[type] is { Count: > 0 } parts)
                return parts[0];
            Entity part = Struct(named[type]);
            if ((part.IsNull ? Struct(named[Returned(named[type])]) : part) is { IsNull: false } held && MemberOf(held, name, named, depth + 1) is { IsNull: false } found)
                return found;
        }

        return default;
    }

    /// <summary>The bases followed before a prefab that is its own base is given up on.</summary>
    private const int MaxBases = 16;

    /// <summary>What a function returns, as written before its name; empty for anything else.</summary>
    private static string Returned(Entities named)
    {
        foreach (Entity item in named)
            if (item.HasComponent<Declares>() && item.GetComponent<Declares>().Name is var word && Analysis.Beside(word, 1) is { IsNull: false } next
                && next.GetComponent<Lexeme>().Token.Is("(") && Analysis.Beside(word, -1) is { IsNull: false } before)
                return before.GetComponent<Lexeme>().Token.Text;
        return "";
    }

    private static Entity Member(Entity body, string name)
    {
        if (body.IsNull)
            return default;
        foreach (Entity child in body.ChildEntities)
        {
            if (child.HasComponent<Named>() && child.GetComponent<Named>().Value == name)
                return child;
        }

        return default;
    }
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
