using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;

namespace XSlang;

// Fade: declarations that do nothing, tagged (Fade.*) for an editor to show faded. Not problems: the stack still compiles.
// Each reads the Means links Resolve made, and how each use uses its target (Word.Given, Word.Changed).

/// <summary>
/// Rule: a uniform, a plain Slang function or constant, a local, a parameter, a field or a method nothing names is never
/// used. What the host calls (<c>shade</c>, <c>update</c>, <c>deform</c>, <c>present</c>), the stack's types, and the members
/// of a struct that conforms to an interface (<c>struct Bent : ISurface</c>: the library calls them through it) aren't,
/// nor is what <see cref="NeverFaded"/> names.
/// </summary>
internal sealed class NeverUsed : QuerySystem<Named, Declares>
{
    private static readonly string[] Entries = ["shade", "update", "deform", "present", "Frame", "Start", "BeforeFrame"];

    public NeverUsed()
    {
        Tags kinds = Tags.Get<Kind.Uniform, Kind.Slang, Kind.Local, Kind.Parameter, Kind.Field>();
        kinds.Add(Tags.Get<Kind.Function, Kind.Global>());
        Filter.AnyTags(kinds);
    }

    protected override void OnUpdate()
    {
        var shown = new NeverFaded(Query.Store);
        foreach (Entity declared in Analysis.Each(Query))
        {
            if (declared.GetIncomingLinks<Means>().Count > 0 || shown.Exempt(declared))
                continue;
            if (declared.Tags.Has<Kind.Slang>() && (Array.IndexOf(Entries, declared.GetComponent<Named>().Value) >= 0 || NamesAType(declared) || Draws(declared)))
                continue;
            if (declared.Parent.Tags.Has<Scope.Struct>() && Conforms(declared.Parent.Parent))
                continue;
            declared.AddTag<Fade.NeverUsed>();
        }
    }

    /// <summary>Whether a function is a frame list's look or geometry, which no list calls: it takes a <c>Pixel</c>, a <c>Meshlet</c>, a <c>Corner</c> or a <c>GridPoint</c> (Docs/xslang/frame-lists.md §5.1).</summary>
    private static bool Draws(Entity item) => item.ChildEntities.Any(scope => scope.Tags.Has<Scope.Function>()
        && scope.ChildEntities.Any(p => p.Tags.Has<Kind.Parameter>() && p.HasComponent<TypeName>() && p.GetComponent<TypeName>().Value is "Pixel" or "Meshlet" or "Corner" or "GridPoint"));

    /// <summary>Whether a struct item conforms to something: a <c>:</c> follows its name.</summary>
    private static bool Conforms(Entity item) =>
        item.HasComponent<Declares>() && Analysis.Beside(item.GetComponent<Declares>().Name, 1) is { IsNull: false } next
        && next.GetComponent<Lexeme>().Token.Is(":");

    /// <summary>Whether a plain Slang item's name follows <c>struct</c>, <c>enum</c>, <c>interface</c>, <c>extension</c> or <c>typedef</c>'s type.</summary>
    private static bool NamesAType(Entity item)
    {
        Entity before = Analysis.Beside(item.GetComponent<Declares>().Name, -1);
        return !before.IsNull && before.GetComponent<Lexeme>().Token.Text is "struct" or "enum" or "interface" or "extension";
    }
}

/// <summary>Rule: a local, or a field of the stack's own struct, given values that nothing reads.</summary>
internal sealed class NeverRead : QuerySystem<Named, Declares>
{
    public NeverRead() => Filter.AnyTags(Tags.Get<Kind.Local, Kind.Field>());

    protected override void OnUpdate()
    {
        var shown = new NeverFaded(Query.Store);
        foreach (Entity declared in Analysis.Each(Query))
        {
            // What is written through a pointer (T* rows) is somewhere else, and read there.
            if (shown.Exempt(declared) || NeverGiven.Is(declared.GetComponent<Declares>().Name, -1, "*"))
                continue;
            IReadOnlyList<Entity> uses = Uses(declared);
            if (uses.Count > 0 && Plain(declared) && uses.All(use => use.Tags.Has<Word.Given>()))
                declared.AddTag<Fade.NeverRead>();
        }
    }

    /// <summary>Whether a field is of a plain Slang struct (a component's are the world's: the host or another stack may read them); locals always are.</summary>
    internal static bool Plain(Entity declared) => !declared.Tags.Has<Kind.Field>() || declared.Parent.Parent.Tags.Has<Kind.Slang>();

    internal static IReadOnlyList<Entity> Uses(Entity declared) => [.. declared.GetIncomingLinks<Means>().Select(link => link.Entity)];
}

/// <summary>
/// Rule: a field of the stack's own struct that is read but never given a value is always 0. A struct built whole
/// (<c>State(…)</c>, <c>State s = { … }</c>, or with an <c>__init</c>) gives all of its fields values.
/// </summary>
internal sealed class NeverGiven : QuerySystem<Named, Declares>
{
    public NeverGiven() => Filter.AllTags(Tags.Get<Kind.Field>());

    protected override void OnUpdate()
    {
        var shown = new NeverFaded(Query.Store);
        foreach (Entity field in Analysis.Each(Query))
        {
            if (shown.Exempt(field))
                continue;
            IReadOnlyList<Entity> uses = NeverRead.Uses(field);
            if (uses.Count == 0 || !NeverRead.Plain(field) || field.GetComponent<Declares>().Name.Tags.Has<Word.Given>())
                continue;
            if (uses.Any(use => use.Tags.HasAny(Tags.Get<Word.Given, Word.Changed>())) || BuiltWhole(field.Parent))
                continue;
            field.AddTag<Fade.NeverGiven>();
        }
    }

    /// <summary>Whether the struct whose body this is is made whole somewhere: a call of its name, a value of it given in braces, or an <c>__init</c> in it.</summary>
    private static bool BuiltWhole(Entity body) =>
        body.GetIncomingLinks<Inside>().Any(link => link.Entity.GetComponent<Lexeme>().Token.Text == "__init")
        || body.Parent.GetIncomingLinks<Means>().Any(link => Analysis.Beside(link.Entity, 1) is { IsNull: false } next && (next.GetComponent<Lexeme>().Token.Is("(") || Braced(next)));

    /// <summary>Whether the name after a type is given values in braces: <c>= { a, b }</c>, not an empty <c>= {}</c>.</summary>
    private static bool Braced(Entity name) => Is(name, 1, "=") && Is(name, 2, "{") && !Is(name, 3, "}");

    internal static bool Is(Entity word, int by, string text) =>
        Analysis.Beside(word, by) is { IsNull: false } beside && beside.GetComponent<Lexeme>().Token.Is(text);
}
