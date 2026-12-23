using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using XSlang;

namespace Xanadu.Slang.Spine;

/// <summary>A module another text uses: its outline, whose names are where they are in its file, and that file; no path for the engine's own.</summary>
public readonly record struct ModuleText(string? Path, string Text);

/// <summary>
/// The modules a frame-list text uses, for an editor to say what its names mean: each one's outline
/// (<see cref="ModuleOutline"/>), theirs too, read again only when its file changes. The engine's own names come first.
/// </summary>
public static partial class SpineOutlines
{
    private readonly record struct Outline(System.DateTime Written, string Text, IReadOnlyList<string> Imports, System.Lazy<HashSet<string>> Words);

    private static readonly ConcurrentDictionary<string, Outline> Held = new();

    /// <summary>What only a frame-list program has at its top level: one that uses no module is still known by it.</summary>
    [GeneratedRegex(@"(?m)^(?:public\s+)?(?:(?:component|tag|event|relation|pool|prefab|singleton|scene)\s+\w|void\s+(?:Frame|Start|BeforeFrame)\s*\(\s*\))")]
    private static partial Regex Top();

    /// <summary>The modules <paramref name="texts"/> use; none when the first isn't a frame-list program's.</summary>
    /// <param name="texts">The texts being edited: a module one of them is isn't read from disk.</param>
    /// <param name="root">The folder modules are named from.</param>
    /// <param name="edited">Texts being edited by their path, read in place of their files.</param>
    public static List<ModuleText> For(IReadOnlyList<string> texts, string root, IReadOnlyDictionary<string, string>? edited = null)
    {
        if (texts.Count == 0 || (SpineModules.ScanHeader(texts[0]) is { Item1.Count: 0, Item2.Count: 0 } && !Top().IsMatch(texts[0])))
            return [];
        var found = new List<ModuleText> { new(null, ModuleOutline.Engine) };
        var seen = new HashSet<string>();
        var next = new Queue<string>();
        foreach (string text in texts)
        {
            (List<string> modules, List<string> imports) = SpineModules.ScanHeader(text);
            seen.UnionWith(modules);
            imports.ForEach(next.Enqueue);
        }

        while (next.TryDequeue(out string? module))
        {
            if (!seen.Add(module) || SpineModules.FindModuleFile(module, [root]) is not { } path)
                continue;
            Outline outline = Of(path, edited);
            found.Add(new ModuleText(path, outline.Text));
            foreach (string import in outline.Imports)
                next.Enqueue(import);
        }

        return found;
    }

    /// <summary>
    /// Every word of the files that use the module <paramref name="text"/> is: a name it declares at its top level that is
    /// among them does something, whatever its own file says. Empty for a text that is no module.
    /// </summary>
    public static HashSet<string> NamedByOpeners(string text, string root)
    {
        HashSet<string> named = [];
        if (SpineModules.ScanHeader(text).Modules is not [var module, ..] || !Directory.Exists(root))
            return named;
        foreach (string path in Directory.EnumerateFiles(root, "*.xs", SearchOption.AllDirectories))
        {
            Outline outline = Of(path);
            if (outline.Imports.Contains(module))
                named.UnionWith(outline.Words.Value);
        }

        return named;
    }

    /// <summary>
    /// The files under <paramref name="root"/> that may name something <paramref name="module"/> declares: they have the word and
    /// use the module, or one that uses it (whose types may hold the module's).
    /// </summary>
    internal static List<string> Naming(string word, string module, string root, IReadOnlyDictionary<string, string>? edited)
    {
        Dictionary<string, (string Path, Outline Outline)> files = Files(root, edited);
        var reach = new HashSet<string> { module };
        for (int before = 0; before != reach.Count;)
        {
            before = reach.Count;
            foreach ((string name, (_, Outline outline)) in files)
            {
                if (outline.Imports.Any(reach.Contains))
                    reach.Add(name);
            }
        }

        return [.. files.Where(file => file.Key != module && reach.Contains(file.Key) && file.Value.Outline.Words.Value.Contains(word)).Select(file => file.Value.Path).Order()];
    }

    /// <summary>The files that use <paramref name="module"/> themselves.</summary>
    internal static List<string> Opening(string module, string root, IReadOnlyDictionary<string, string>? edited) =>
        [.. Files(root, edited).Values.Where(file => file.Outline.Imports.Contains(module)).Select(file => file.Path).Order()];

    /// <summary>A file's whole text, as it is being edited or on disk.</summary>
    internal static string TextOf(string path, IReadOnlyDictionary<string, string>? edited) =>
        edited is not null && edited.TryGetValue(path, out string? text) ? text : File.ReadAllText(path);

    /// <summary>The name of every module under <paramref name="root"/>.</summary>
    internal static IEnumerable<string> Modules(string root) =>
        Directory.Exists(root) ? Directory.EnumerateFiles(root, "*.xs", SearchOption.AllDirectories).Select(path => NameOf(path, root)).Order() : [];

    /// <summary>Every module's file by the name its path gives it.</summary>
    private static Dictionary<string, (string Path, Outline Outline)> Files(string root, IReadOnlyDictionary<string, string>? edited) =>
        !Directory.Exists(root) ? [] : Directory.EnumerateFiles(root, "*.xs", SearchOption.AllDirectories)
            .ToDictionary(path => NameOf(path, root), path => (path, Of(path, edited)));

    private static string NameOf(string path, string root) =>
        Path.ChangeExtension(Path.GetRelativePath(root, path), null).Replace(Path.DirectorySeparatorChar, '.');

    private static Outline Of(string path, IReadOnlyDictionary<string, string>? edited = null)
    {
        if (edited is not null && edited.TryGetValue(path, out string? now))
            return Read(default, now);
        System.DateTime written = File.GetLastWriteTimeUtc(path);
        return Held.TryGetValue(path, out Outline known) && known.Written == written ? known : Held[path] = Read(written, File.ReadAllText(path));

        Outline Read(System.DateTime at, string text) => new(at, ModuleOutline.Of(text), SpineModules.ScanHeader(text).Imports,
            new(() => [.. Lexer.Read(text, path, []).Where(token => token.IsWord).Select(token => token.Text)]));
    }
}
