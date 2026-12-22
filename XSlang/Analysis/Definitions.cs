using Friflo.Engine.ECS;

namespace XSlang;

/// <summary>
/// Where a name leads: every declaration it may mean (several when overloads fit a call, or structs have a member of a
/// receiver whose type isn't known), or, on a declaration's own name (<paramref name="Declares"/>), itself.
/// </summary>
/// <param name="At">Where the name asked about starts.</param>
public sealed record Definition(string Name, Place At, bool Declares, IReadOnlyList<Place> Targets);

/// <summary>A use of a declaration; not <paramref name="Sure"/> when its receiver's type isn't known, so it may be another's of that name.</summary>
public readonly record struct Use(Place At, bool Sure);

/// <summary>Following a word to the names of what it means, by the analysis's links; the other way, to every word that may mean one.</summary>
internal static class Definitions
{
    /// <summary>The words that name what <paramref name="word"/> means; empty when nothing read declares it.</summary>
    public static Entity[] Of(Entity word, Modules modules)
    {
        if (ModuleNamed(word) is { } module)
            return modules.FileOf(module) is { IsNull: false } file && NameOf(file) is { IsNull: false } name ? [name] : [];
        if (word.GetIncomingLinks<Declares>() is { Count: > 0 })
            return [word];
        if (!word.HasComponent<Means>())
            return StringOf(word) is { IsNull: false } text ? [text] : [];
        Entity meant = word.GetComponent<Means>().Target;
        IEnumerable<Entity> found = word.Tags.Has<Word.Guessed>() ? Guesses(word) : Overloads.For(word, meant);
        return [.. found.Where(item => item.HasComponent<Declares>()).Select(item => item.GetComponent<Declares>().Name)];
    }

    /// <summary>Every word that may mean what <paramref name="name"/> declares (a module's name: the uses of the module), and whether it is certain.</summary>
    public static IEnumerable<(Entity Word, bool Sure)> UsesOf(Entity name, Modules modules)
    {
        if (ModuleNamed(name) is { } module)
        {
            return Analysis.Each(name.Store.Query<Parsed>().AnyTags(Tags.Get<Kind.Import>()))
                .Where(item => ((ImportItem)item.GetComponent<Parsed>().Item).Module == module).Select(item => (LastOfPath(item), true));
        }

        if (name.GetIncomingLinks<Declares>() is not { Count: > 0 } declares)
            return [];
        Entity declared = declares[0].Entity;
        IEnumerable<Entity> linked = Overloads.Of(declared).SelectMany(one => one.GetIncomingLinks<Means>().Select(link => link.Entity));
        // A guess links to the first of what it may mean, so the others' are found by name.
        IEnumerable<Entity> guessed = declared.Parent.Tags.Has<Scope.Struct>() ? name.Store.Query<Lexeme>().AllTags(Tags.Get<Word.Guessed>()).ToEntityList()
            .Where(word => Text(word) == Text(name)) : [];
        return linked.Concat(guessed).Distinct().Where(word => Of(word, modules).Contains(name)).Select(word => (word, !word.Tags.Has<Word.Guessed>()));
    }

    /// <summary>The members a guess may mean: a call's the methods of its name, else the fields.</summary>
    private static IEnumerable<Entity> Guesses(Entity word)
    {
        bool called = Text(Analysis.Beside(word, 1)) == "(";
        Entity[] members = [.. word.Store.ComponentIndex<Named, string>()[Text(word)!].Where(item => item.Parent.Tags.Has<Scope.Struct>())];
        Entity[] fit = [.. members.Where(member => Overloads.Calls(member) == called)];
        return fit.Length > 0 ? fit : members;
    }

    /// <summary>The module a word in <c>module a.b;</c> or <c>using a.b as c;</c> is part of the name of; null for any other, the alias too.</summary>
    private static string? ModuleNamed(Entity word)
    {
        if (word.HasComponent<Inside>() || word.Tags.Has<Word.Keyword>())
            return null;
        // The statement's first word: back past the path.
        Entity first = word;
        while (Text(Analysis.Beside(first, -1)) == ".")
            first = Analysis.Beside(first, -2);
        return Text(Analysis.Beside(first, -1)) is "module" or "using" ? Path(first) : null;
    }

    private static string Path(Entity first)
    {
        string path = Text(first)!;
        for (Entity at = first; Text(Analysis.Beside(at, 1)) == "." && Analysis.Beside(at, 2) is { IsNull: false } next; at = next)
            path += "." + Text(next);
        return path;
    }

    private static Entity NameOf(Entity file) =>
        Analysis.Items(file).FirstOrDefault(item => item.Tags.Has<Kind.Module>()) is { IsNull: false } module ? LastOfPath(module) : default;

    /// <summary>The last word of the module's name in a <c>module</c> or <c>using</c> item.</summary>
    private static Entity LastOfPath(Entity item)
    {
        int start = item.GetComponent<Parsed>().Item.At.Start;
        Entity at = Analysis.Words(item.Parent).FirstOrDefault(word => word.GetComponent<Lexeme>().Token.Start >= start);
        while (Text(at) is "public" or "module" or "using")
            at = Analysis.Beside(at, 1);
        while (Text(Analysis.Beside(at, 1)) == ".")
            at = Analysis.Beside(at, 2);
        return at;
    }

    /// <summary>The name of the string whose length a word is (<c>StoryLength</c> of <c>string Story = "…";</c>); null for any other word.</summary>
    private static Entity StringOf(Entity word)
    {
        const string length = "Length";
        string name = Text(word)!;
        return !name.EndsWith(length, StringComparison.Ordinal) ? default
            : word.Store.ComponentIndex<Named, string>()[name[..^length.Length]]
                .FirstOrDefault(item => item.HasComponent<Parsed>() && item.GetComponent<Parsed>().Item is StringItem && item.HasComponent<Declares>()) is { IsNull: false } text
            ? text.GetComponent<Declares>().Name : default;
    }

    private static string? Text(Entity word) => word.IsNull ? null : word.GetComponent<Lexeme>().Token.Text;
}
