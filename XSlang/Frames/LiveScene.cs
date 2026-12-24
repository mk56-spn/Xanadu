namespace XSlang.Frames;

/// <summary>A component or tag of a live entity: its type and the whole member, as its source has them.</summary>
public readonly record struct LiveMember(string Type, string Text);

/// <summary>
/// An entity of a <see cref="LiveScene"/>. <paramref name="Key"/> is what it is known by for as long as the document lives,
/// in the running world too: an entity the source had is its number there, one made since any other.
/// </summary>
public sealed record LiveNode(uint Key, string Prefab, string? Name, IReadOnlyList<LiveMember> Members, IReadOnlyList<LiveNode> Children)
{
    public IEnumerable<LiveNode> Tree => Children.SelectMany(c => c.Tree).Prepend(this);

    /// <summary>The entity's own member of a type, whatever its module is called there; null for one from its prefab.</summary>
    public LiveMember? MemberOf(string type) => Members.Cast<LiveMember?>().FirstOrDefault(m => SceneEdit.Bare(m!.Value.Type) == SceneEdit.Bare(type));

    /// <summary>The entity with its members as <paramref name="edit"/> leaves them in a scene of it alone; it refuses what it would in the source.</summary>
    internal LiveNode? With(Func<string, SceneEdited> edit, out string? refused)
    {
        string alone = $"scene _\n{{\n    {Prefab}\n    {{\n{string.Concat(Members.Select(m => $"        {m.Text};\n"))}    }}\n}}\n";
        SceneEdited edited = edit(alone);
        refused = edited.Refused;
        return edited.Text is null ? null : this with { Members = LiveScene.Read(edited.Text)[0].Roots[0].Members };
    }
}

/// <summary>A <c>scene</c> block as its entities, each with a key: what an editor shows and changes while the source waits.</summary>
public sealed record LiveScene(string Name, IReadOnlyList<LiveNode> Roots)
{
    /// <summary>Every entity, a parent before its children, as <see cref="SceneBlockItem.Nodes"/> has them.</summary>
    public IEnumerable<LiveNode> Nodes => Roots.SelectMany(r => r.Tree);

    public LiveNode? Find(uint key) => Nodes.FirstOrDefault(n => n.Key == key);
    public LiveNode? ParentOf(uint key) => Nodes.FirstOrDefault(n => n.Children.Any(c => c.Key == key));

    /// <summary>The scenes of a file, each entity keyed by its number, or by <paramref name="keys"/> in the order written.</summary>
    /// <exception cref="XsError">The text doesn't read.</exception>
    public static IReadOnlyList<LiveScene> Read(string text, Func<string, IReadOnlyList<uint>?>? keys = null)
    {
        return [.. FrameParser.ParseFile("scene", text, []).Items.OfType<SceneBlockItem>().Select(Scene)];

        LiveScene Scene(SceneBlockItem block)
        {
            uint number = 0;
            IReadOnlyList<uint>? given = keys?.Invoke(block.Name);
            return new LiveScene(block.Name, [.. block.Roots.Select(Node)]);

            LiveNode Node(SceneNode node)
            {
                uint key = number++;
                return new LiveNode(given?[(int)key] ?? key, node.Prefab, node.Name, [.. node.Members.Select(m => new LiveMember(m.Type, m.Text))], [.. node.Children.Select(Node)]);
            }
        }
    }

    /// <summary>Whether it has the same entities in the same places, whatever their keys and values.</summary>
    public bool Shaped(LiveScene other) => Name == other.Name && Same(Roots, other.Roots, (_, _) => true);

    /// <summary>Whether it says the same, whatever the keys and spacing.</summary>
    public bool Says(LiveScene other) => Name == other.Name && Same(Roots, other.Roots, (a, b) => a.Members.Select(Packed).SequenceEqual(b.Members.Select(Packed)));

    private static bool Same(IReadOnlyList<LiveNode> a, IReadOnlyList<LiveNode> b, Func<LiveNode, LiveNode, bool> members) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Prefab == p.Second.Prefab && p.First.Name == p.Second.Name
            && members(p.First, p.Second) && Same(p.First.Children, p.Second.Children, members));

    private static string Packed(LiveMember member) => string.Concat(member.Text.Where(c => !char.IsWhiteSpace(c)));

    /// <summary>The scene with one entity as <paramref name="change"/> makes it; null takes it out.</summary>
    internal LiveScene Changed(uint key, Func<LiveNode, LiveNode?> change) => this with { Roots = Changed(Roots, key, change) };

    private static IReadOnlyList<LiveNode> Changed(IReadOnlyList<LiveNode> nodes, uint key, Func<LiveNode, LiveNode?> change) =>
    [
        .. nodes.Select(n => n.Key == key ? change(n) : n.Tree.Any(t => t.Key == key) ? n with { Children = Changed(n.Children, key, change) } : n).OfType<LiveNode>(),
    ];

    /// <summary>The scene with <paramref name="node"/> put into <paramref name="parent"/> (<see cref="SceneChange.None"/>: its top) before its child <paramref name="before"/> (none: last).</summary>
    internal LiveScene With(LiveNode node, uint parent, uint before)
    {
        return parent == SceneChange.None ? this with { Roots = Put(Roots) } : Changed(parent, p => p with { Children = Put(p.Children) });

        IReadOnlyList<LiveNode> Put(IReadOnlyList<LiveNode> nodes)
        {
            int at = nodes.TakeWhile(n => n.Key != before).Count();
            return [.. nodes.Take(at), node, .. nodes.Skip(at)];
        }
    }
}
