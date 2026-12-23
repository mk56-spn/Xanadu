using Friflo.Engine.ECS;

namespace XSlang;

/// <summary>A top-level name a file can write, and the alias it goes after when it is reached through one.</summary>
/// <param name="Near">How near it is: 1 the file's own, 2 those it sees by their bare name, 3 those behind an alias.</param>
internal sealed record SeenName(Entity Declared, Offered What, string? Alias, int Near);

/// <summary>
/// The top-level names one file can write, by the rules a use is resolved by (<see cref="Modules"/>): its own, the engine's
/// components, those of the modules it opens, and each public name of a module it names, after its alias.
/// </summary>
internal sealed class Visible
{
    public IReadOnlyList<SeenName> Names { get; }

    public Visible(Entity file, Modules modules)
    {
        ILookup<Entity, string> aliases = Analysis.Items(file).Select(item => item.GetComponent<Parsed>().Item).OfType<ImportItem>()
            .Where(import => import.Alias is not null && !modules.FileOf(import.Module).IsNull)
            .ToLookup(import => modules.FileOf(import.Module), import => import.Alias!);
        var names = new List<SeenName>();
        foreach (Entity declared in Analysis.Each(file.Store.Query<Named, Declares>()))
        {
            Entity home = declared.Parent;
            if (!home.HasComponent<SourceText>() || declared.Tags.HasAny(Tags.Get<Kind.Module, Kind.Use>()) || declared.Parent.IsNull)
                continue;
            if (declared.Tags.Has<Kind.Import>())
            {
                if (home == file)
                    names.Add(new SeenName(declared, Offering.Of(declared), null, 1));
                continue;
            }

            bool bare = modules.Sees(file, declared);
            // A module opened whole gives all it has; through its alias only what it marks public.
            string[] through = !modules.Named(home) || NeverFaded.Public(declared) ? [.. aliases[home]] : [];
            if (!bare && through.Length == 0)
                continue;
            Offered what = Offering.Of(declared);
            // A string's length is a name beside it: string Story = "…" gives StoryLength.
            Offered? length = declared.HasComponent<Parsed>() && declared.GetComponent<Parsed>().Item is StringItem ? what with { Name = what.Name + "Length", Type = "uint" } : null;
            foreach (Offered one in length is null ? [what] : (Offered[])[what, length])
            {
                if (bare)
                    names.Add(new SeenName(declared, one, null, home == file ? 1 : 2));
                foreach (string alias in through)
                    names.Add(new SeenName(declared, one, alias, 3));
            }
        }

        Names = names;
    }
}

/// <summary>One of a function's parameters, or a type's fields as its constructor takes them: <c>float radius</c>.</summary>
/// <param name="Any">Whether any number may be given for it: <c>Part parts…</c>.</param>
internal sealed record Parameter(string Type, string Name, bool Any)
{
    /// <summary>The words that come before a parameter's type.</summary>
    private static readonly string[] Modes = ["in", "inout", "out", "ref", "const", "each"];

    /// <summary>The parameters in brackets, as <see cref="Offered.Takes"/> writes them.</summary>
    public static List<Parameter> Of(string? takes)
    {
        var found = new List<Parameter>();
        if (takes is null || takes.Length < 3)
            return found;
        for (int k = 1, from = 1, depth = 0; k < takes.Length; k++)
        {
            char c = takes[k];
            if ((c == ',' && depth == 0) || k == takes.Length - 1)
            {
                found.Add(One(takes[from..k]));
                from = k + 1;
            }
            else
                depth += c is '(' or '[' or '<' or '{' ? 1 : c is ')' or ']' or '>' or '}' ? -1 : 0;
        }

        return found;
    }

    private static Parameter One(string written)
    {
        string text = written.Split('=')[0].Trim();
        bool any = text.EndsWith('…');
        List<string> words = [.. text.TrimEnd('…').Split(' ', StringSplitOptions.RemoveEmptyEntries)];
        words.RemoveAll(word => Array.IndexOf(Modes, word) >= 0);
        return words.Count switch
        {
            0 => new Parameter("", "", any),
            1 => new Parameter(words[0], "", any),
            _ => new Parameter(string.Concat(words[..^1]), words[^1].Split('[')[0], any),
        };
    }
}
