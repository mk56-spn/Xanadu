using Friflo.Engine.ECS;

namespace XSlang;

/// <summary>
/// What the Fade rules leave alone, because the texts read can't show that it does nothing, or it is there for its place:
/// <list type="bullet">
/// <item>what is <c>public</c>, and a public type's fields: other modules use them;</item>
/// <item>fields of the rows the host shares (an inbox's, an outbox's, a <c>[Host]</c> list's), and of the structs in them: it writes and reads them;</item>
/// <item>padding (<c>pad0</c>, <c>unused</c>, <c>reserved</c>);</item>
/// <item>an event's first <c>Entity</c>: <c>Press[]</c> finds each entity's events by it;</item>
/// <item>parameters that say what a function is or runs over (Docs/xslang/frame-lists.md §5.1): a <c>Pixel</c>, a corner's
/// primitive, <c>[Threads]</c>' and <c>[Groups]</c>' numbers, an event, an entity's events (<c>Press[] presses</c>), a relation;</item>
/// <item>a member something may name through a receiver whose type isn't known (<see cref="Fade.Unsure"/>).</item>
/// </list>
/// </summary>
internal sealed class NeverFaded
{
    private static readonly string[] Drawn = ["Pixel", "Meshlet", "Corner", "GridPoint"];
    private static readonly string[] Paddings = ["pad", "padding", "unused", "reserved"];

    /// <summary>The names of the structs the host shares.</summary>
    private readonly HashSet<string> _shared = new(StringComparer.Ordinal);
    private readonly EntityStore _store;

    public NeverFaded(EntityStore store)
    {
        _store = store;
        foreach (Entity item in Analysis.Each(store.Query<Parsed>()))
        {
            if (item.GetComponent<Parsed>().Item is Declaration declared and (InboxItem or OutboxItem or BlockItem or ListItem { Host: true }))
                Share(TypeBodies.Unaliased(declared.Type));
        }
    }

    public bool Exempt(Entity declared)
    {
        if (declared.Tags.Has<Fade.Unsure>())
            return true;
        if (declared.Tags.Has<Kind.Parameter>())
            return Fixed(declared);
        if (declared.Tags.Has<Kind.Local>())
            return false;
        if (Public(declared))
            return true;
        if (!declared.Parent.Tags.Has<Scope.Struct>())
            return false;
        Entity owner = declared.Parent.Parent;
        return Public(owner) || (declared.Tags.Has<Kind.Field>() && (Padding(declared) || Target(declared, owner)
            || (owner.HasComponent<Named>() && _shared.Contains(owner.GetComponent<Named>().Value))));
    }

    private void Share(string type)
    {
        if (!_shared.Add(type))
            return;
        foreach (Entity item in _store.ComponentIndex<Named, string>()[type])
        {
            foreach (Entity body in item.ChildEntities)
            {
                if (!body.Tags.Has<Scope.Struct>())
                    continue;
                foreach (Entity field in body.ChildEntities)
                {
                    if (field.HasComponent<TypeName>())
                        Share(field.GetComponent<TypeName>().Value);
                }
            }
        }
    }

    /// <summary>Whether <c>public</c> is written before a declaration's name, in its own statement.</summary>
    internal static bool Public(Entity declared)
    {
        if (!declared.HasComponent<Declares>())
            return false;
        for (Entity word = Analysis.Beside(declared.GetComponent<Declares>().Name, -1); !word.IsNull; word = Analysis.Beside(word, -1))
        {
            Token token = word.GetComponent<Lexeme>().Token;
            if (token.Is("public"))
                return true;
            if (token.Is(";") || token.Is("{") || token.Is("}"))
                return false;
        }

        return false;
    }

    private static bool Padding(Entity field) =>
        Array.IndexOf(Paddings, field.GetComponent<Named>().Value.Trim('_').TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')) >= 0;

    private static bool Target(Entity field, Entity owner) =>
        owner.Tags.Has<Kind.Event>() && Type(field) == "Entity" && field.Parent.ChildEntities.First(child => child.Tags.Has<Kind.Field>()) == field;

    /// <summary>Whether a parameter is there for what it makes of its function, used in its body or not.</summary>
    private bool Fixed(Entity parameter)
    {
        string? type = Type(parameter);
        if (type is null)
            return false;
        if (Array.IndexOf(Drawn, type) >= 0 || ChangeEvents.KindOf(type) is not null)
            return true;
        foreach (Entity item in _store.ComponentIndex<Named, string>()[type])
        {
            if (item.Tags.HasAny(Tags.Get<Kind.Event, Kind.Relation>()))
                return true;
        }

        return OfEvents(parameter, type) || parameter.Parent.ChildEntities.Any(other => other.Tags.Has<Kind.Parameter>() && Type(other) == "Corner")
            || (type is "uint" or "int" && Threaded(parameter.Parent));
    }

    /// <summary>
    /// Whether a parameter is an entity's events (<c>T[] name</c>), or may be an event of a module not read here: written
    /// plain through its alias (<c>touch.TouchStarted t</c>), where a component would be <c>in</c> or <c>ref</c>.
    /// </summary>
    private bool OfEvents(Entity parameter, string type)
    {
        Entity word = Analysis.Beside(parameter.GetComponent<Declares>().Name, -1);
        if (Is(word, "]"))
            return Is(Analysis.Beside(word, -1), "[");
        if (!Is(word, type) || !Is(Analysis.Beside(word, -1), ".") || _store.ComponentIndex<Named, string>()[type].Count > 0)
            return false;
        while (Is(Analysis.Beside(word, -1), "."))
            word = Analysis.Beside(word, -2);
        return Is(Analysis.Beside(word, -1), "(") || Is(Analysis.Beside(word, -1), ",");
    }

    private static bool Is(Entity word, string text) => !word.IsNull && word.GetComponent<Lexeme>().Token.Is(text);

    /// <summary>Whether a function has <c>[Threads(…)]</c> or <c>[Groups(…)]</c> on it.</summary>
    private static bool Threaded(Entity function)
    {
        Entity item = function.Parent;
        if (!item.HasComponent<Declares>())
            return false;
        int start = item.GetComponent<Parsed>().Item.At.Start;
        for (Entity word = Analysis.Beside(item.GetComponent<Declares>().Name, -1); !word.IsNull; word = Analysis.Beside(word, -1))
        {
            Token token = word.GetComponent<Lexeme>().Token;
            if (token.Start < start)
                return false;
            if (token.Is("Threads") || token.Is("Groups"))
                return true;
        }

        return false;
    }

    private static string? Type(Entity declared) => declared.HasComponent<TypeName>() ? declared.GetComponent<TypeName>().Value : null;
}
