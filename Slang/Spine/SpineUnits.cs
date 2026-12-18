using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The units a plan compiles in (Docs/xslang/spine.md §2.1): one per package its files come from (a folder for files
/// outside every package), groups whose <c>use</c>s go round in a cycle merged into one, ordered with every unit after the ones
/// it uses. Unit 0 is <see cref="Base"/>: what the compiler declares itself (built-in components, the CPU's components,
/// the IDE's watches), which every unit uses. Each unit lowers to its own precompiled Slang module
/// (<see cref="SpineUnitModules"/>), so an edit rebuilds its unit and the units that use it, and nothing else.
/// </summary>
internal sealed class SpineUnits
{
    /// <summary>The compiler's own unit, first in every plan.</summary>
    public const string Base = "spine";

    /// <summary>A unit's dependencies, every one it reaches, in unit order.</summary>
    public sealed record Unit(string Name, int Index, IReadOnlyList<int> Closure);

    private readonly Dictionary<string, int> _byGroup;
    private readonly Dictionary<string, string> _groupOfLabel;

    public IReadOnlyList<Unit> Order { get; }

    private SpineUnits(IReadOnlyList<Unit> order, Dictionary<string, int> byGroup, Dictionary<string, string> groupOfLabel)
    {
        Order = order;
        _byGroup = byGroup;
        _groupOfLabel = groupOfLabel;
    }

    /// <summary>The package owning <paramref name="module"/>: the manifest with the longest prefix of it; null for none.</summary>
    private static string? PackageOf(string module, IReadOnlyList<PackageManifest>? packages) =>
        packages?.Where(p => PackageManifests.Owns(p.Name, module)).MaxBy(p => p.Name.Length)?.Name;

    /// <summary>The unit a declaration from <paramref name="label"/> belongs to.</summary>
    public Unit Of(string label) => Order[IndexOf(label)];

    /// <summary>Its unit's place in <see cref="Order"/>: the order plan-wide numbers are given out in.</summary>
    public int IndexOf(string label) =>
        IsBuiltin(label) ? 0 : _byGroup.TryGetValue(_groupOfLabel.GetValueOrDefault(label) ?? FolderOf(label), out int unit) ? unit : 0;

    /// <summary>Whether the compiler made what <paramref name="label"/> names (no file of the program's says it).</summary>
    public static bool IsBuiltin(string label) =>
        label.Length == 0 || !label.Contains('/') && !label.Contains('\\') && label.StartsWith("spine", StringComparison.Ordinal);

    /// <summary>A file's folder under the Spine root (<c>engine/rich</c> for <c>engine/rich/layout.xs</c>); empty at the root.</summary>
    public static string FolderOf(string label)
    {
        string path = label.Replace('\\', '/');
        int root = path.LastIndexOf("Spine/", StringComparison.OrdinalIgnoreCase);
        if (root >= 0)
            path = path[(root + "Spine/".Length)..];
        int slash = path.LastIndexOf('/');
        return slash < 0 ? "" : path[..slash];
    }

    /// <summary>
    /// The units of a program's files: a file's group is the package that owns its module (Docs/xslang/spine.md §2.1),
    /// or, outside every package, its folder; the groups' <c>use</c>s order them.
    /// </summary>
    public static SpineUnits Of(IReadOnlyList<(string Label, string Text)> files, IReadOnlyList<PackageManifest>? packages = null)
    {
        // Each file's group and module names, and each group's uses.
        var groupOfModule = new Dictionary<string, string>(StringComparer.Ordinal);
        var groupOfLabel = new Dictionary<string, string>(StringComparer.Ordinal);
        var folders = new SortedSet<string>(StringComparer.Ordinal);
        var scanned = new List<(string Folder, List<string> Uses)>();
        foreach ((string label, string text) in files)
        {
            if (IsBuiltin(label))
                continue;
            (List<string> modules, List<string> fileUses) = SpineModules.ScanHeader(text);
            string folder = modules.Select(m => PackageOf(m, packages)).FirstOrDefault(p => p is not null) is { } package
                ? "package " + package : FolderOf(label);
            groupOfLabel[label] = folder;
            folders.Add(folder);
            foreach (string module in modules)
                groupOfModule[module] = folder;
            scanned.Add((folder, fileUses));
        }
        var uses = folders.ToDictionary(folder => folder, _ => new SortedSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach ((string folder, List<string> used) in scanned)
            foreach (string module in used)
                if (groupOfModule.TryGetValue(module, out string? to) && to != folder)
                    uses[folder].Add(to);

        List<List<string>> components = Strong(folders, uses);
        // A merged unit by its groups' names; the root folder is "main".
        var componentOf = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int c = 0; c < components.Count; c++)
            foreach (string folder in components[c])
                componentOf[folder] = c;
        var deps = components.Select(_ => new SortedSet<int>()).ToList();
        foreach ((string folder, SortedSet<string> to) in uses)
            foreach (string other in to)
                if (componentOf[other] != componentOf[folder])
                    deps[componentOf[folder]].Add(componentOf[other]);

        // Dependencies first; among the ready, by name, so the order holds still while the program's code changes.
        string Name(int c) => string.Join('+', components[c].Select(group =>
            group.StartsWith("package ", StringComparison.Ordinal) ? group["package ".Length..] : group.Length == 0 ? "main" : group));
        var placed = new List<int>();
        var left = new HashSet<int>(Enumerable.Range(0, components.Count));
        while (left.Count > 0)
        {
            int next = left.Where(c => deps[c].All(d => !left.Contains(d))).OrderBy(Name, StringComparer.Ordinal).First();
            placed.Add(next);
            left.Remove(next);
        }

        var order = new List<Unit> { new(Base, 0, []) };
        var indexOf = new Dictionary<int, int>();
        var byFolder = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (int c in placed)
        {
            int index = order.Count;
            indexOf[c] = index;
            var closure = new SortedSet<int> { 0 };
            foreach (int d in deps[c])
            {
                closure.Add(indexOf[d]);
                closure.UnionWith(order[indexOf[d]].Closure);
            }
            order.Add(new Unit(Name(c), index, [.. closure]));
            foreach (string folder in components[c])
                byFolder[folder] = index;
        }

        return new SpineUnits(order, byFolder, groupOfLabel);
    }

    /// <summary>The strongly connected components of the folders' uses (Tarjan), each sorted by name.</summary>
    private static List<List<string>> Strong(IEnumerable<string> nodes, Dictionary<string, SortedSet<string>> edges)
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var low = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new Stack<string>();
        var onStack = new HashSet<string>(StringComparer.Ordinal);
        var found = new List<List<string>>();

        void Visit(string node)
        {
            index[node] = low[node] = index.Count;
            stack.Push(node);
            onStack.Add(node);
            foreach (string next in edges[node])
            {
                if (!index.ContainsKey(next))
                {
                    Visit(next);
                    low[node] = Math.Min(low[node], low[next]);
                }
                else if (onStack.Contains(next))
                    low[node] = Math.Min(low[node], index[next]);
            }
            if (low[node] != index[node])
                return;
            var component = new List<string>();
            string member;
            do
            {
                member = stack.Pop();
                onStack.Remove(member);
                component.Add(member);
            } while (member != node);
            component.Sort(StringComparer.Ordinal);
            found.Add(component);
        }

        foreach (string node in nodes)
            if (!index.ContainsKey(node))
                Visit(node);
        return found;
    }
}
