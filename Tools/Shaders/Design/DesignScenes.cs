using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Friflo.Engine.ECS;
using Xanadu.Host.Tools.ShaderEditing;
using XSlang;
using XSlang.Frames;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// A row of the UI section's tree: a scene of the open stack (its <see cref="Node"/> null), or one of its entities.
/// <see cref="Parent"/> is its parent's row (-1 for a scene), <see cref="Size"/> the rows it is with what is inside.
/// </summary>
internal sealed record DesignRow(string File, string Scene, LiveNode? Node, int Parent, int Size, bool Container)
{
    /// <summary>The scene used here whose entity this is, given values of its own by the use (<see cref="SceneUses"/>); null for one written here.</summary>
    public string? PartOf { get; init; }

    /// <summary>Its entity's key; none for a scene.</summary>
    public uint Key => Node?.Key ?? SceneChange.None;

    /// <summary>Whether it stands at its scene's top, where only a Position places it.</summary>
    public bool IsRoot(IReadOnlyList<DesignRow> rows) => Node is not null && rows[Parent].Node is null;

    /// <summary>What it is called: its name, or its prefab's.</summary>
    public string Label => Node is null ? Scene : Node.Name ?? Bare(Node.Prefab);

    public static string Bare(string type) => type[(type.LastIndexOf('.') + 1)..];
}

/// <summary>The scenes of the open stack's files, as the document has them, in rows.</summary>
internal sealed class DesignScenes
{
    /// <summary>What each prefab of the stack is built on.</summary>
    private readonly Dictionary<string, string> _bases = new(StringComparer.Ordinal);

    public IReadOnlyList<DesignRow> Rows { get; private set; } = [];

    /// <summary>Reads what the stack's prefabs are built on; one that doesn't read adds none.</summary>
    public void ReadPrefabs(Entity session)
    {
        _bases.Clear();
        foreach (Entity file in Texts.StackFiles(session))
        {
            try
            {
                foreach (PrefabItem prefab in FrameParser.ParseFile(Texts.Label(file), Texts.Buffer(file).Text, []).Items.OfType<PrefabItem>())
                    if (prefab.Base is { } from)
                        _bases[prefab.Name] = from;
            }
            catch (XsError)
            {
            }
        }
    }

    /// <summary>A scene with more widgets than the section holds, which isn't listed; null when all are.</summary>
    public string? TooBig { get; private set; }

    public void List(DesignFiles files)
    {
        var rows = new List<DesignRow>();
        TooBig = null;
        // What each scene of the stack names: inside a use of it, such a name is its entity and not another.
        Dictionary<string, HashSet<string>> named = (files.Document is null ? [] : files.Names).SelectMany(f => files.Document!.Scenes(f))
            .GroupBy(s => s.Name).ToDictionary(g => g.Key, g => g.First().Nodes.Select(n => n.Name).OfType<string>().ToHashSet());
        foreach (string file in files.Document is null ? [] : files.Names)
        {
            foreach (LiveScene scene in files.Document!.Scenes(file))
            {
                int top = rows.Count, size = 1 + scene.Nodes.Count();
                if (top + size > IdeDesignLink.Most)
                {
                    TooBig ??= scene.Name;
                    continue;
                }
                rows.Add(new DesignRow(file, scene.Name, null, -1, size, true));
                foreach (LiveNode root in scene.Roots)
                    Put(root, top, null);

                void Put(LiveNode node, int parent, string? inside)
                {
                    int row = rows.Count;
                    // Inside a use, and inside its parts, a name of the used scene is a part.
                    string? partOf = inside is not null && node.Name is null && named[inside].Contains(node.Prefab) ? inside : null;
                    string? within = named.ContainsKey(node.Prefab) ? node.Prefab : partOf;
                    rows.Add(new DesignRow(file, scene.Name, node, parent, node.Tree.Count(), Holds(node.Prefab, node.Children.Count > 0)) { PartOf = partOf });
                    foreach (LiveNode child in node.Children)
                        Put(child, row, within);
                }
            }
        }

        Rows = rows;
    }

    public void Forget() => (Rows, TooBig) = ([], null);

    /// <summary>These show something of their own; those of <see cref="Full"/> have what is in them already.</summary>
    private static readonly HashSet<string> Leaves =
        ["Button", "Label", "Words", "Divider", "Spacer", "ProgressBar", "CheckBox", "RadioButton", "SliderBar", "SwitchBox", "Placeholder", "Item", "IconView"];
    private static readonly HashSet<string> Full = ["TextField", "NumberField", "Dropdown", "Menu", "ContextMenu"];

    /// <summary>Whether it can hold others: whatever isn't made from one of those, or has some already.</summary>
    private bool Holds(string prefab, bool holdsSome)
    {
        string name = DesignRow.Bare(prefab);
        for (int i = 0; i < 8; i++)
        {
            if (Full.Contains(name) || Leaves.Contains(name))
                return holdsSome && Leaves.Contains(name);
            if (!_bases.TryGetValue(name, out string? from))
                break;
            name = DesignRow.Bare(from);
        }

        return true;
    }

    /// <summary>The rows as the IDE's world shows them, <paramref name="selected"/> the current one; a branch is open until it is folded there.</summary>
    public IdeFileRow[] Shown(int selected)
    {
        var shown = new IdeFileRow[Rows.Count];
        var paths = new string[Rows.Count];
        for (int i = 0; i < shown.Length; i++)
        {
            DesignRow row = Rows[i];
            paths[i] = row.Node is null ? row.Scene : $"{paths[row.Parent]}/{row.Key}";
            shown[i] = new IdeFileRow
            {
                Name = IdeFileRow.Name48.Of(IdeRowsBuilder.Plain(Named(row))),
                Parent = row.Parent < 0 ? IdeFileRow.None : (uint)row.Parent,
                Key = IdeRowsBuilder.KeyOf(paths[i]),
                Flags = IdeFileRow.Pickable | (row.Size > 1 ? IdeFileRow.Branch | IdeFileRow.Reveal : 0) | (i == selected ? IdeFileRow.Current : 0),
            };
        }

        return shown;
    }

    /// <summary>A row's words: its name and what it is, or what it says.</summary>
    private static string Named(DesignRow row)
    {
        if (row.Node is not { } node)
            return "scene " + row.Scene;
        string prefab = DesignRow.Bare(node.Prefab);
        string? says = node.Members.Select(m => Regex.Match(m.Text, """ "((?:[^"\\]|\\.)*)" """.Trim())).FirstOrDefault(m => m.Success) is { } words ? Regex.Replace(words.Groups[1].Value, @"\\(.)", "$1") : null;
        return node.Name is { } name ? $"{name}, {prefab}" : says is not null ? $"{prefab} \"{says}\"" : prefab;
    }
}
