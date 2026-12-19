using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;

namespace XSlang;

/// <summary>
/// A lint rule over the items read as <typeparamref name="TItem"/>: <see cref="Check"/> looks at each in turn and says
/// what is wrong with <see cref="Problem"/>. A rule's summary is the rule, in a line.
/// </summary>
internal abstract class Rule<TItem> : QuerySystem<Parsed> where TItem : Item
{
    protected override void OnUpdate()
    {
        foreach (Entity item in Analysis.Each(Query))
        {
            if (item.GetComponent<Parsed>().Item is TItem parsed)
                Check(parsed, item);
        }
    }

    protected abstract void Check(TItem parsed, Entity item);

    /// <summary>Says what is wrong with <paramref name="item"/>, on <paramref name="line"/>.</summary>
    protected static void Problem(Entity item, int line, string text) => Analysis.Report(item, text, line);

    /// <summary>The token right after the word that names <paramref name="item"/>; null when it names nothing or is last.</summary>
    protected static Token? After(Entity item) =>
        item.HasComponent<Declares>() && Analysis.Beside(item.GetComponent<Declares>().Name, 1) is { IsNull: false } next
            ? next.GetComponent<Lexeme>().Token
            : null;

    /// <summary>The list, image, resource, inbox, outbox, block or query of that name; null when the stack has none.</summary>
    protected Declaration? Declared(string name)
    {
        foreach (Entity named in Query.Store.ComponentIndex<Named, string>()[name])
        {
            if (named.HasComponent<Parsed>() && named.GetComponent<Parsed>().Item is Declaration declaration)
                return declaration;
        }

        return null;
    }

    /// <summary>Whether the stack declares an event named <paramref name="name"/>.</summary>
    protected bool DeclaresEvent(string name) => DeclaresItem<EventItem>(name);

    /// <summary>Whether the stack declares a component named <paramref name="name"/>.</summary>
    protected bool DeclaresComponent(string name) => DeclaresItem<ComponentItem>(name);

    /// <summary>Whether the stack declares a tag named <paramref name="name"/>.</summary>
    protected bool DeclaresTag(string name) => DeclaresItem<TagItem>(name);

    private bool DeclaresItem<TItem>(string name) where TItem : Item
    {
        foreach (Entity named in Query.Store.ComponentIndex<Named, string>()[name])
            if (named.HasComponent<Parsed>() && named.GetComponent<Parsed>().Item is TItem)
                return true;
        return false;
    }

    /// <summary>The component declared with <paramref name="name"/>; null when the stack declares none.</summary>
    protected ComponentItem? ComponentNamed(string name)
    {
        foreach (Entity named in Query.Store.ComponentIndex<Named, string>()[name])
            if (named.HasComponent<Parsed>() && named.GetComponent<Parsed>().Item is ComponentItem component)
                return component;
        return null;
    }
}

/// <summary>A lint rule over one kind of item only (<typeparamref name="TKind"/>), so its query walks only those.</summary>
internal abstract class Rule<TKind, TItem> : Rule<TItem> where TKind : struct, ITag where TItem : Item
{
    protected Rule() => Filter.AllTags(Tags.Get<TKind>());
}

/// <summary>A lint rule over every system.</summary>
internal abstract class SystemRule : Rule<Kind.System, SystemItem>;
