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
            if (item.GetComponent<Parsed>().Item is TItem said)
                Check(said, item);
        }
    }

    protected abstract void Check(TItem said, Entity item);

    /// <summary>Says what is wrong with <paramref name="item"/>, on <paramref name="line"/>.</summary>
    protected static void Problem(Entity item, int line, string text) => Analysis.Report(item, text, line);

    /// <summary>The token right after the word that names <paramref name="item"/>; null when it names nothing or is last.</summary>
    protected static Token? After(Entity item)
    {
        if (!item.HasComponent<Declares>())
            return null;
        Entity[] words = Analysis.Words(item.Parent);
        int at = Array.IndexOf(words, item.GetComponent<Declares>().Name);
        return at + 1 < words.Length ? words[at + 1].GetComponent<Lexeme>().Token : null;
    }

    /// <summary>The list, image, resource, inbox, outbox, block or query of that name; null when the stack has none.</summary>
    protected Declaration? Declared(string name)
    {
        foreach (Entity named in Query.Store.ComponentIndex<Named, string>()[name])
        {
            if (named.GetComponent<Parsed>().Item is Declaration declaration)
                return declaration;
        }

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
