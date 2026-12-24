using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Friflo.Engine.ECS;
using Xanadu.Host.Tools.ShaderEditing;
using XSlang;
using XSlang.Frames;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// A row of the UI section's tree: a scene of the open stack (<see cref="Number"/> -1), or one of its entities.
/// <see cref="Parent"/> is its parent's row (-1 for a scene), <see cref="Size"/> the rows it is with what is inside.
/// </summary>
internal sealed record DesignRow(Entity File, SceneBlockItem Block, int Number, SceneNode? Node, int Parent, int Size, bool Container)
{
    public string Scene => Block.Name;

    /// <summary>Whether it stands at its scene's top, where only a Position places it.</summary>
    public bool IsRoot(IReadOnlyList<DesignRow> rows) => Node is not null && rows[Parent].Node is null;

    /// <summary>What it is called: its name, or its prefab's.</summary>
    public string Label => Node is null ? Scene : Node.Name ?? Bare(Node.Prefab);

    public static string Bare(string type) => type[(type.LastIndexOf('.') + 1)..];
}

/// <summary>The <c>scene</c> blocks of the open stack's files as rows, read again when a text changed. A file that doesn't read keeps the rows it had.</summary>
internal sealed class DesignScenes
{
    private readonly Dictionary<Entity, (int Version, XsFile? File)> _files = [];


    public IReadOnlyList<DesignRow> Rows { get; private set; } = [];

    /// <summary>Why a file doesn't read; null when all do.</summary>
    public string? Problem { get; private set; }

    public void Forget()
    {
        _files.Clear();
        (Rows, Problem) = ([], null);
    }

    /// <summary>Reads the files whose text changed; whether any did.</summary>
    public bool Read(Entity session)
    {
        List<Entity> files = Texts.StackFiles(session);
        bool changed = files.Count != _files.Count;
        foreach (Entity gone in _files.Keys.Except(files).ToList())
            changed |= _files.Remove(gone);
        foreach (Entity file in files)
        {
            int version = Texts.Buffer(file).Version;
            _files.TryGetValue(file, out var was);
            if (was.File is not null && was.Version == version)
                continue;
            if (!changed)
                Problem = null;
            changed = true;
            try
            {
                _files[file] = (version, FrameParser.ParseFile(Texts.Label(file), Texts.Buffer(file).Text, []));
            }
            catch (XsError error)
            {
                Problem = error.Message;
                _files[file] = (version, was.File ?? new XsFile(Texts.Label(file), "", [], []));
            }
        }

        if (changed)
            Rows = Listed(files);
        return changed;
    }

    private List<DesignRow> Listed(List<Entity> files)
    {
        var bases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Item item in files.SelectMany(f => _files[f].File!.Items))
        {
            if (item is PrefabItem { Base: { } from } prefab)
                bases[prefab.Name] = from;
        }

        var rows = new List<DesignRow>();
        foreach (Entity file in files.Where(f => !Texts.IsReadOnly(f)))
        {
            foreach (SceneBlockItem scene in _files[file].File!.Items.OfType<SceneBlockItem>())
            {
                int top = rows.Count, number = 0;
                if (top + 1 + scene.Nodes.Count() > IdeDesignLink.Most)
                    return rows;
                rows.Add(new DesignRow(file, scene, -1, null, -1, 1 + scene.Nodes.Count(), true));
                foreach (SceneNode root in scene.Roots)
                    Put(root, top);

                void Put(SceneNode node, int parent)
                {
                    int row = rows.Count;
                    rows.Add(new DesignRow(file, scene, number++, node, parent, node.Tree.Count(), node.Children.Count > 0 || Holds(node.Prefab)));
                    foreach (SceneNode child in node.Children)
                        Put(child, row);
                }
            }
        }

        return rows;

        // A button and a label show words; whatever else a widget is made from can hold others.
        bool Holds(string prefab)
        {
            string name = DesignRow.Bare(prefab);
            for (int i = 0; i < 8 && bases.TryGetValue(name, out string? from); i++)
                name = DesignRow.Bare(from);
            return name is not ("Button" or "Label" or "Words");
        }
    }

    /// <summary>The rows as the IDE's world shows them, <paramref name="selected"/> the current one; a branch is open until it is folded there.</summary>
    public IdeFileRow[] Shown(int selected)
    {
        var shown = new IdeFileRow[Rows.Count];
        var paths = new string[Rows.Count];
        var children = new int[Rows.Count];
        for (int i = 0; i < shown.Length; i++)
        {
            DesignRow row = Rows[i];
            paths[i] = row.Node is not { } node ? row.Scene : $"{paths[row.Parent]}/{children[row.Parent]++}:{node.Prefab}:{node.Name}";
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
        string? says = node.Members.Select(m => Regex.Match(m.Text, "\"([^\"]*)\"")).FirstOrDefault(m => m.Success)?.Groups[1].Value;
        return node.Name is { } name ? $"{name}, {prefab}" : says is not null ? $"{prefab} \"{says}\"" : prefab;
    }
}
