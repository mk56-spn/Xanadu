using System.Text;
using System.Text.RegularExpressions;

namespace XSlang.Frames;

/// <summary>An entity of a scene, or a prefab, that reacts.</summary>
/// <param name="Scene">The scene it is in; null for a prefab.</param>
/// <param name="Number">Its number in the scene.</param>
/// <param name="Name">What problems call it.</param>
internal sealed record Reactive(SceneBlockItem? Scene, int Number, string Name, PrefabItem? Prefab, SceneNode? Node, IReadOnlyList<ReactionBlock> Blocks, int Line)
{
    public IEnumerable<DriveStep> Drives => Blocks.SelectMany(b => b.Steps).OfType<DriveStep>();
}

/// <summary>A file with its reactions lowered.</summary>
/// <param name="Lines">For each line added at its end, from <paramref name="FirstLine"/> on, the line it was made for.</param>
/// <param name="Reacting">What reacts in it, as written.</param>
internal sealed record ReactedFile(string Label, string Text, int FirstLine, IReadOnlyList<int> Lines, IReadOnlyList<Reactive> Reacting);

/// <summary>
/// Reactions (<c>when</c>, <c>always</c>, <c>on</c>) of scenes and prefabs as ordinary systems over the state in
/// <c>engine.react</c> and <c>engine.rich.letters</c> (Docs/xslang/reactive-ui.md §6). Each entity takes the component its
/// lanes are in where its reactions stood, and the systems, with the <c>React()</c> that calls them, go at the file's end.
/// </summary>
internal static partial class SceneReactions
{
    public const string List = "React";

    /// <summary>Whether a text looks to have a reaction in it, without reading it.</summary>
    public static bool Any(string text) => Block().IsMatch(text);

    /// <summary>The file lowered; null when nothing in it reacts, or it can't be read, which the parser then says.</summary>
    /// <param name="singletons">The names each module's singletons have: writing one is no field to drive.</param>
    public static ReactedFile? Lower(string label, string text, Func<string, IReadOnlySet<string>> singletons, List<XsError> problems)
    {
        if (!Any(text))
            return null;
        XsFile file;
        try { file = FrameParser.ParseFile(label, text, []); }
        catch (XsError) { return null; }
        List<Reactive> reacting = [.. file.Items.OfType<SceneBlockItem>().SelectMany(InScene), .. file.Items.OfType<PrefabItem>()
            .Where(p => p.Reactions is not null).Select(p => new Reactive(null, 0, $"prefab {p.Name}", p, null, p.Reactions!, p.Line))];
        if (reacting.Count == 0)
            return null;

        FrameModule module = FrameProgram.Module(file);
        var writer = new ReactionWriter(file, module, Written(module, singletons));
        List<(int Start, int End, string Text)> edits = [];
        foreach (Reactive one in reacting)
        {
            try
            {
                string state = writer.Add(one);
                foreach (ReactionBlock block in one.Blocks)
                    edits.Add((block.At.Start, block.At.End, new string('\n', text.AsSpan(block.At.Start, block.At.End - block.At.Start).Count('\n'))));
                int at = one.Node is { } node ? file.Tokens[node.Open].End : one.Blocks[0].At.Start;
                edits.Add((at, at, state));
            }
            catch (XsError problem) { problems.Add(problem); }
        }

        if (problems.Count > 0)
            return null;
        edits.Add(file.Items.OfType<ModuleItem>().FirstOrDefault() is { } named ? (named.At.End, named.At.End, writer.Usings) : (0, 0, writer.Usings));
        string kept = Edited(text, edits);
        List<(int From, string Text)> added = writer.Systems();
        return new ReactedFile(label, $"{kept}\n{string.Join('\n', added.Select(a => a.Text))}\n", kept.Count(c => c == '\n') + 2, [.. added.Select(a => a.From)], reacting);
    }

    private static IEnumerable<Reactive> InScene(SceneBlockItem scene) => scene.Nodes
        .Select((node, number) => new Reactive(scene, number, node.Name ?? $"a {node.Prefab} of {scene.Name}", null, node, node.Reactions ?? [], node.Line))
        .Where(one => one.Blocks.Count > 0);

    /// <summary>Every singleton the module can name, as it would write it.</summary>
    private static HashSet<string> Written(FrameModule module, Func<string, IReadOnlySet<string>> singletons) =>
    [
        .. singletons(module.Name),
        .. module.Open.SelectMany(singletons),
        .. module.Aliases.SelectMany(a => singletons(a.Value).Select(name => $"{a.Key}.{name}")),
    ];

    /// <summary>The singletons in each file, by the name of its module, found without reading the file.</summary>
    public static Func<string, IReadOnlySet<string>> Singletons(IReadOnlyList<(string Label, string Text)> files)
    {
        var known = new Lazy<ILookup<string, string>>(() => files
            .SelectMany(f => Singleton().Matches(f.Text).Select(m => (Module: Module(f), Name: m.Groups[1].Value)))
            .ToLookup(s => s.Module, s => s.Name));
        return module => known.Value[module].ToHashSet();

        static string Module((string Label, string Text) f) =>
            ModuleName().Match(f.Text) is { Success: true } named ? named.Groups[1].Value : System.IO.Path.GetFileNameWithoutExtension(f.Label);
    }

    private static string Edited(string text, List<(int Start, int End, string Text)> edits)
    {
        var built = new StringBuilder(text.Length + 256);
        int done = 0;
        foreach ((int start, int end, string with) in edits.OrderBy(e => e.Start).ThenBy(e => e.End))
        {
            built.Append(text, done, start - done).Append(with);
            done = end;
        }

        return built.Append(text, done, text.Length - done).ToString();
    }

    [GeneratedRegex(@"\bwhen\s*\(|\balways\s*\{|\bon\s+[\w.]+\s*\{|\beach\s+letter\b")]
    private static partial Regex Block();

    [GeneratedRegex(@"^[ \t]*(?:\[Scratch\]\s*)?(?:public\s+)?singleton\s+(\w+)", RegexOptions.Multiline)]
    private static partial Regex Singleton();

    [GeneratedRegex(@"^[ \t]*module\s+([\w.]+)\s*;", RegexOptions.Multiline)]
    private static partial Regex ModuleName();
}
