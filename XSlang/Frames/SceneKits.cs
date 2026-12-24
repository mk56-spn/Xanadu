using System.Text.RegularExpressions;

namespace XSlang.Frames;

/// <summary>
/// The modules a scene's widgets come from, and what a file has to say to use one: its <c>using</c>, and the calls its frame
/// list makes. A widget an editor adds brings both, so it works when the game runs from the source.
/// </summary>
public static class SceneKits
{
    public const string Ui = "ui.ui2d", Theme = "ui.theme", Text = "engine.text", Menu = "ui.menu", Field = "ui.field", Number = "ui.number",
        Slider = "ui.slider", Controls = "ui.controls", Icons = "ui.icons";

    /// <param name="Name">What the palette, and a file that didn't use it yet, calls it.</param>
    /// <param name="Hears">Whether <c>HandleInput</c> is in the frame list, after those before it here.</param>
    /// <param name="Lays">Whether <c>Layout</c> is, before the widgets' own.</param>
    /// <param name="Needs">A module that has to be used with it.</param>
    private sealed record Kit(string Module, string Name, bool Hears = false, bool Lays = false, string? Needs = null);

    private static readonly Kit[] All =
    [
        new(Ui, "ui", Hears: true), new(Theme, "theme"), new(Text, "text"), new(Menu, "menu", Hears: true), new(Field, "fields", Hears: true),
        new(Number, "numbers", Hears: true, Lays: true, Needs: Field), new(Slider, "slider", Hears: true), new(Controls, "controls", Hears: true, Needs: Slider),
        new(Icons, "icons"),
    ];

    private static readonly Regex Named = new($@"(?<![\w.])({string.Join('|', All.Select(k => k.Name))})\.", RegexOptions.CultureInvariant);

    /// <summary>What code of the palette's calls a module.</summary>
    public static string NameOf(string module) => All.First(k => k.Module == module).Name;

    /// <summary>The changes that have a file use the modules some code of the palette's names, for those that ask nothing of its frame list.</summary>
    public static IEnumerable<SceneChange> Uses(string code) => In(code).Where(m => All.First(k => k.Module == m) is { Hears: false }).Select(m => new UseModule(m));

    /// <summary>What a file calls each module's names by; what it doesn't use, by what <see cref="Use"/> will have it.</summary>
    internal static IReadOnlyDictionary<string, string> Prefixes(string text) => All.ToDictionary(k => k.Module, k => SceneEdit.Prefix(text, k.Module) ?? Alias(text, k));

    /// <summary>The modules some code of the palette's names, as <see cref="All"/> calls them.</summary>
    internal static IEnumerable<string> In(string code) => Named.Matches(code).Select(m => All.First(k => k.Name == m.Groups[1].Value).Module).Distinct();

    /// <summary>Code of the palette's as a file with these prefixes writes it.</summary>
    internal static string Written(string code, IReadOnlyDictionary<string, string> prefixes) =>
        Named.Replace(code, m => prefixes[All.First(k => k.Name == m.Groups[1].Value).Module]);

    /// <summary>The palette's own module says every name as the palette does.</summary>
    internal static string Usings => string.Concat(All.Select(k => $"using {k.Module} as {k.Name};\n"));

    /// <summary>The theme is used without a name, as files do; a name another module has here already gets a longer one.</summary>
    private static string Alias(string text, Kit kit)
    {
        string name = kit.Name;
        while (Regex.IsMatch(text, $@"^[ \t]*using\s+[\w.]+\s+as\s+{name}\s*;", RegexOptions.Multiline))
            name += "Kit";
        return kit.Module == Theme ? "" : name + ".";
    }

    /// <summary>The file using <paramref name="module"/>, its calls in the frame list that has <c>ui.HandleInput()</c>. A file without one only gets the <c>using</c>.</summary>
    internal static string Use(string text, string module)
    {
        if (module == Ui)
            return text; // A file without it has no widgets.
        Kit kit = All.First(k => k.Module == module);
        if (kit.Needs is { } needs)
            text = Use(text, needs);
        if (SceneEdit.Prefix(text, module) is null)
        {
            string alias = Alias(text, kit).TrimEnd('.');
            text = new Regex(@"^([ \t]*using\s+ui\.ui2d\b[^;\n]*;)", RegexOptions.Multiline).Replace(text, $"$1\nusing {module}{(alias.Length > 0 ? " as " + alias : "")};", 1);
        }

        if (SceneEdit.Prefix(text, module) is not { } own || SceneEdit.Prefix(text, Ui) is not { } ui)
            return text;
        if (kit.Hears && Call(text, own + "HandleInput") is null)
        {
            int after = All.TakeWhile(k => k != kit).Where(k => k.Hears)
                .Select(k => SceneEdit.Prefix(text, k.Module) is { } prefix && Call(text, prefix + "HandleInput") is { } call ? call.Index + call.Length : -1).Max();
            if (after >= 0)
                text = Beside(text, after, $"{own}HandleInput();");
        }
        if (kit.Lays && Call(text, own + "Layout") is null && Call(text, ui + "Layout") is { } layout)
            text = $"{text[..layout.Index]}{own}Layout();{(Alone(text, layout.Index + layout.Length) ? "\n" + Indent(text, layout.Index) : " ")}{text[layout.Index..]}";
        return text;
    }

    /// <summary>A call as a statement of its own, not one in a comment.</summary>
    private static Match? Call(string text, string name) =>
        Regex.Matches(text, $@"(?<![\w.]){Regex.Escape(name)}\(\);").FirstOrDefault(m => !text[(text.LastIndexOf('\n', m.Index) + 1)..m.Index].Contains("//", StringComparison.Ordinal));

    private static string Beside(string text, int after, string call) =>
        $"{text[..after]}{(Alone(text, after) ? "\n" + Indent(text, after - 1) : " ")}{call}{text[after..]}";

    /// <summary>Whether nothing but a comment is on the line from here.</summary>
    private static bool Alone(string text, int from)
    {
        int end = text.IndexOf('\n', from);
        string rest = text[from..(end < 0 ? text.Length : end)].Trim();
        return rest.Length == 0 || rest.StartsWith("//", StringComparison.Ordinal);
    }

    private static string Indent(string text, int at)
    {
        int line = text.LastIndexOf('\n', at) + 1;
        return string.Concat(text[line..].TakeWhile(c => c is ' ' or '\t'));
    }
}
