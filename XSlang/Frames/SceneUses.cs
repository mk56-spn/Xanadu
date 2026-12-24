namespace XSlang.Frames;

/// <summary>An entity as a scene spawns it: a scene's node, with what a use of its scene changed.</summary>
/// <param name="Line">The line it is spawned on: its own, or that of the use it comes from.</param>
internal sealed class SceneMade(string prefab, int line)
{
    public string Prefab { get; } = prefab;
    public int Line { get; } = line;
    public List<string> Names { get; } = [];
    public List<(string Type, string Text, int Line)> Members { get; } = [];
    public List<SceneMade> Children { get; } = [];
    /// <summary>The numbers that say where it is written: its place in the scene that changed it last, and one its reactions are found by.</summary>
    public List<(string Scene, int Number, uint Shape)> Numbers { get; } = [];
    public IReadOnlyList<ReactionBlock>? Reactions { get; set; }

    public IEnumerable<SceneMade> Tree => Children.SelectMany(c => c.Tree).Prepend(this);
}

/// <summary>
/// Scenes inside scenes: <c>Card Left { Box(…); Title { Text("A"); } Badge { } }</c> in a scene, where <c>Card</c> is another scene of the
/// file, spawns that scene there. What stands in the braces changes this use alone: a member of the use is its topmost entity's,
/// a name of the used scene (<c>Title</c>) gives that entity's members, and any other entity is added inside. A member replaces the one written
/// with the same word.
/// </summary>
internal sealed class SceneUses(string label, IReadOnlyList<SceneBlockItem> scenes)
{
    private readonly Dictionary<string, SceneBlockItem> _scenes = scenes.ToDictionary(s => s.Name, StringComparer.Ordinal);
    private readonly Dictionary<SceneNode, int> _numbers = scenes.SelectMany(s => s.Nodes.Select((n, i) => (n, i)))
        .ToDictionary(p => p.n, p => p.i, (IEqualityComparer<SceneNode>)ReferenceEqualityComparer.Instance);
    private readonly List<string> _inside = [];

    /// <summary>What a scene spawns, its uses of others written out.</summary>
    public IReadOnlyList<SceneMade> Made(SceneBlockItem scene)
    {
        _inside.Add(scene.Name);
        SceneMade[] made = [.. scene.Roots.Select(r => Make(scene, r, null))];
        _inside.RemoveAt(_inside.Count - 1);
        return made;
    }

    /// <param name="line">The line of the use everything here comes from; null in the scene being written.</param>
    private SceneMade Make(SceneBlockItem scene, SceneNode node, int? line)
    {
        if (!_scenes.TryGetValue(node.Prefab, out SceneBlockItem? used))
        {
            var plain = new SceneMade(node.Prefab, line ?? node.Line);
            Change(plain, scene, node, line);
            foreach (SceneNode child in node.Children)
                plain.Children.Add(Make(scene, child, line));
            return plain;
        }

        if (_inside.Contains(used.Name))
            throw new XsError(label, node.Line, $"scene {used.Name} is inside itself: {string.Join(" in ", _inside.SkipWhile(s => s != used.Name).Reverse().Prepend(used.Name))}");
        if (used.Roots.Count != 1)
            throw new XsError(label, node.Line, $"scene {used.Name} has {used.Roots.Count} entities at its top; one used inside another has one, with the rest in it");
        _inside.Add(used.Name);
        SceneMade made = Make(used, used.Roots[0], line ?? node.Line);
        _inside.RemoveAt(_inside.Count - 1);
        // The entities a use may change by name: the used scene's own, not those this use adds.
        Dictionary<string, SceneMade> named = [];
        foreach (SceneMade part in made.Tree)
            foreach (string name in part.Names)
                named.TryAdd(name, part);
        Change(made, scene, node, line);
        Fill(made, node);
        return made;

        void Fill(SceneMade into, SceneNode from)
        {
            foreach (SceneNode child in from.Children)
            {
                if (child.Name is null && named.TryGetValue(child.Prefab, out SceneMade? part))
                {
                    Change(part, scene, child, line);
                    Fill(part, child);
                }
                else
                    into.Children.Add(Make(scene, child, line));
            }
        }
    }

    /// <summary>Gives an entity what a node says of it: its members, name, reactions and place in the source.</summary>
    private void Change(SceneMade made, SceneBlockItem scene, SceneNode node, int? line)
    {
        foreach (SceneMember member in node.Members)
        {
            var written = (member.Type, member.Text, line ?? member.Line);
            int same = made.Members.FindIndex(m => m.Type == member.Type);
            if (same < 0)
                made.Members.Add(written);
            else
                made.Members[same] = written;
        }

        if (node.Name is { } name)
            made.Names.Add(name);
        // An entity that reacts is found by its place in the scene its reactions are in, so it keeps that one too.
        if (made.Reactions is null)
            made.Numbers.Clear();
        else if (node.Reactions is not null)
            throw new XsError(label, node.Line, $"{node.Prefab} reacts already in its own scene: a use can't give it other reactions");
        made.Numbers.Add((scene.Name, _numbers[node], scene.Shape));
        made.Reactions ??= node.Reactions;
    }
}
