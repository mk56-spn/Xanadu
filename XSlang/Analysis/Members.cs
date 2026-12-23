using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using XSlang.Frames;

namespace XSlang;

/// <summary>
/// Resolve: every field or method after a dot or an arrow linked to its declaration in the struct its receiver is: <c>s.light</c>, with
/// <c>s</c> a <c>State</c>, means <c>State</c>'s <c>light</c>. A receiver whose type isn't known (a call's result, the host's
/// <c>state</c>) means the stack's member of that name, when one of its structs has one (all of them are
/// <see cref="Fade.Unsure"/> when several do), else its one top-level item of that name (<c>tabs.Update()</c>, through a
/// module's alias); a known type that isn't one of
/// the stack's (<c>p.x</c> on a <c>float2</c>) means nothing.
/// </summary>
internal sealed class ResolveMembers : QuerySystem<Lexeme>
{
    /// <summary>What a pool, an inbox, a list and an entity's events have beside their rows' fields.</summary>
    private static readonly string[] Rows = ["count", "rows", "slot", "ensure", "capacity", "id", "add", "clear", "setCount", "data", "countOf", "clearSlot", "setCountOf", "addTo", "arrived", "answered", "pending", "send"];

    public ResolveMembers() => Filter.AllTags(Tags.Get<Word.Member>());

    protected override void OnUpdate()
    {
        var named = Query.Store.ComponentIndex<Named, string>();
        var modules = new Modules(Query.Store);
        var types = new TypeBodies(named, modules);
        // In order, so a.b.c finds b before c needs it.
        foreach (Entity word in Analysis.Each(Query).OrderBy(word => word.Id))
        {
            string name = word.GetComponent<Lexeme>().Token.Text;
            Entities candidates = named[name];
            Entity receiver = Receiver(word);
            if (ModuleOf(word, receiver) is { } module)
            {
                if (modules.Public(module, candidates) is { IsNull: false } exported)
                    word.AddComponent(new Means(exported));
                else if (modules.Holds(module))
                    word.AddTag<Word.Unknown>();
                continue;
            }

            Typed? of = TypeBodies.TypeOf(receiver) ?? types.Called(word);
            Entity known = of is { } typed ? types.Struct(typed) : default;
            if (candidates.Count == 0)
            {
                // A type of the texts' own that has nothing of that name; a pool's or an inbox's rows aren't its row's.
                if (Body(receiver).IsNull && !known.IsNull && Array.IndexOf(Rows, name) < 0)
                    word.AddTag<Word.Unknown>();
                continue;
            }

            Entity meant = Body(receiver) is { IsNull: false } body ? types.MemberOf(body, name)
                : of is not null ? types.MemberOf(known, name)
                : AnyOf(word, [.. candidates], receiver.IsNull);
            if (!meant.IsNull)
                word.AddComponent(new Means(meant));
        }
    }

    /// <summary>
    /// The module an alias before the dot stands for; null when a value is there. A type after a hidden alias is still the
    /// module's (<c>text.Text line</c> where a parameter is named <c>text</c>): a name follows it.
    /// </summary>
    private static string? ModuleOf(Entity word, Entity receiver)
    {
        if (receiver.IsNull || Text(Analysis.Beside(word, -1)) != "." || Analysis.Beside(word, -2) != receiver)
            return null;
        Entity meant = receiver.GetComponent<Means>().Target;
        if (!meant.Tags.Has<Kind.Import>())
        {
            Entity next = Analysis.Beside(word, 1);
            if (next.IsNull || !next.Tags.Has<Word.Name>() && Text(next) is not ("*" or "[") || Text(Analysis.Beside(receiver, -1)) == ".")
                return null;
            meant = Modules.Alias(word.Parent, Text(receiver)!);
            if (!next.Tags.Has<Word.Name>() && meant is { IsNull: false } && !Analysis.Beside(word, 2).Tags.Has<Word.Name>())
                return null;
        }

        return meant.IsNull ? null : ((ImportItem)meant.GetComponent<Parsed>().Item).Module;
    }

    /// <summary>What a member of an unknown receiver means: the first struct's that has it, else (<paramref name="alias"/>: the receiver may be a module's) the only top-level item.</summary>
    private static Entity AnyOf(Entity word, Entity[] candidates, bool alias)
    {
        Entity[] members = [.. candidates.Where(candidate => candidate.Parent.Tags.Has<Scope.Struct>())];
        if (members.Length > 1)
        {
            foreach (Entity member in members)
                member.AddTag<Fade.Unsure>();
            word.AddTag<Word.Guessed>();
        }

        if (members.Length > 0)
            return members[0];
        Entity[] items = [.. candidates.Where(candidate => candidate.HasComponent<Parsed>() && !candidate.Tags.Has<Kind.Import>())];
        return alias && items.Length == 1 ? items[0] : default;
    }

    private static string? Text(Entity word) => word.IsNull ? null : word.GetComponent<Lexeme>().Token.Text;

    /// <summary>The word whose value is before the dot: <c>s</c> in <c>s.light</c> and in <c>s.lights[k].on</c>; null for a call's result.</summary>
    private static Entity Receiver(Entity member)
    {
        Entity before = Analysis.Beside(member, -2);
        if (before.IsNull || Text(Analysis.Beside(member, -1)) is not ("." or "->"))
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
}
