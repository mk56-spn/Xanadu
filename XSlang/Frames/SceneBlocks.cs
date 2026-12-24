using System.Text.RegularExpressions;

namespace XSlang.Frames;

/// <summary>
/// <c>scene Name { … }</c>: entities written as a tree. Only values stand in one: no loops, conditions or statements, so
/// each entity has one place in the source, where an editor can write it back (<see cref="SceneSource"/>).
/// </summary>
/// <param name="Roots">The entities at its top.</param>
public sealed record SceneBlockItem(Span At, int Line, string Name, IReadOnlyList<SceneNode> Roots) : Item(At, Line)
{
    /// <summary>Every entity, a parent before its children, in the order written: an entity's place here is its number.</summary>
    public IEnumerable<SceneNode> Nodes => Roots.SelectMany(r => r.Tree);

    /// <summary>
    /// A number for which entities the scene has and in what order, whatever their values: an entity spawned from another
    /// shape of the scene may have another's number now. 24 bits, so a float holds it.
    /// </summary>
    public uint Shape => Shaped(Roots, 2166136261) & 0xFFFFFF;

    private static uint Shaped(IReadOnlyList<SceneNode> nodes, uint shape)
    {
        foreach (SceneNode node in nodes)
        {
            foreach (char c in $"{node.Prefab} {node.Name}{{")
                shape = unchecked((shape ^ c) * 16777619);
            shape = unchecked((Shaped(node.Children, shape) ^ '}') * 16777619);
        }

        return shape ^ (shape >> 24);
    }
}

/// <summary>One entity of a scene: <c>ui.Button Quit { members, then children }</c>.</summary>
/// <param name="Prefab">The prefab it is made from, as written.</param>
/// <param name="Name">Its name, which is a tag code finds it by; null without one.</param>
/// <param name="Open">The token of its <c>{</c>.</param>
public sealed record SceneNode(string Prefab, string? Name, IReadOnlyList<SceneMember> Members, IReadOnlyList<SceneNode> Children, int Line, int Open)
{
    public IReadOnlyList<ReactionBlock>? Reactions { get; init; }

    /// <summary>The tokens of its prefab's first word and of its <c>}</c>.</summary>
    public int From { get; init; }
    public int Close { get; init; }

    public IEnumerable<SceneNode> Tree => Children.SelectMany(c => c.Tree).Prepend(this);
}

/// <summary>A component or tag of a scene's entity: tokens <paramref name="From"/> up to <paramref name="To"/>, its <c>;</c> left out.</summary>
/// <param name="Type">The type, or the function that returns the component, as written.</param>
/// <param name="Text">The whole member as written.</param>
public sealed record SceneMember(string Type, string Text, int From, int To, int Line);

/// <summary>Reads <c>scene</c> blocks, and turns each into the system that spawns it.</summary>
public static class SceneBlocks
{
    /// <summary>What the component that numbers a scene's entities is named by, before the scene's name.</summary>
    public const string NumberPrefix = "_sceneNode_";

    /// <summary>Whether <c>[public] scene Name {</c> is next; <c>scene Name = "file";</c> names a scene file instead.</summary>
    internal static bool Ahead(Cursor cursor)
    {
        int k = cursor.Peek().Is("public") ? 1 : 0;
        return cursor.Peek(k).Is("scene") && cursor.Peek(k + 1).IsWord && cursor.Peek(k + 2).Is("{");
    }

    /// <summary>Whether a text looks to have a scene in it, without reading it.</summary>
    public static bool Any(string text) => Regex.IsMatch(text, @"^[ \t]*(public\s+)?scene\s+\w+\s*\{", RegexOptions.Multiline);

    internal static SceneBlockItem Parse(Cursor cursor)
    {
        Token first = cursor.Peek();
        bool exported = cursor.Accept("public");
        cursor.Expect("scene");
        string name = cursor.Name();
        cursor.Expect("{");
        List<SceneNode> roots = [];
        while (!cursor.Accept("}"))
        {
            if (Entity(cursor) is not { } root)
                throw cursor.Error($"scene {name} holds entities: 'Prefab [Name] {{ … }}'");
            roots.Add(root);
        }

        SceneBlockItem scene = new(new Span(first.Start, cursor.Tokens[cursor.At - 1].End), first.Line, name, roots) { Exported = exported };
        HashSet<string> names = [name];
        foreach (SceneNode node in scene.Nodes)
            if (node.Name is { } own && !names.Add(own))
                throw new XsError(cursor.Label, node.Line, $"scene {name}: {own} is named twice");
        return scene;
    }

    /// <summary>An entity if one is next: a type, perhaps a name, and a <c>{</c>. Otherwise the cursor stays.</summary>
    private static SceneNode? Entity(Cursor cursor)
    {
        int from = cursor.At;
        Token at = cursor.Peek();
        if (!at.IsWord)
            return null;
        string prefab = cursor.Type();
        string? name = cursor.Peek().IsWord ? cursor.Name() : null;
        if (!cursor.Peek().Is("{"))
        {
            cursor.At = from;
            return null;
        }

        int open = cursor.At;
        cursor.Expect("{");
        List<SceneMember> members = [];
        List<SceneNode> children = [];
        List<ReactionBlock> reactions = [];
        while (!cursor.Accept("}"))
        {
            if (ReactionBlocks.Ahead(cursor))
            {
                reactions.Add(ReactionBlocks.Parse(cursor));
                continue;
            }
            if (Entity(cursor) is { } child)
            {
                children.Add(child);
                continue;
            }

            Token start = cursor.Peek();
            if (start.IsWord && start.Text is "if" or "for" or "while" or "switch" or "return" or "do")
                throw cursor.Error($"a scene holds only entities and their values: '{start.Text}' belongs in a system");
            SceneMember member = Member(cursor);
            if (children.Count > 0)
                throw new XsError(cursor.Label, member.Line, $"write {member.Type} before the entities inside {name ?? prefab}");
            members.Add(member);
        }

        return new SceneNode(prefab, name, members, children, at.Line, open) { Reactions = reactions.Count > 0 ? reactions : null, From = from, Close = cursor.At - 1 };
    }

    /// <summary><c>Tag;</c>, <c>Component(…);</c> or <c>function(…);</c>.</summary>
    private static SceneMember Member(Cursor cursor)
    {
        int from = cursor.At;
        Token at = cursor.Peek();
        string type = cursor.Type();
        if (cursor.Accept("(") && !cursor.Accept(")"))
        {
            do
                cursor.Expression();
            while (cursor.Accept(","));
            cursor.Expect(")");
        }

        int to = cursor.At;
        cursor.Expect(";");
        return new SceneMember(type, cursor.Text(from, to), from, to, at.Line);
    }

    /// <summary>
    /// The file with each scene in place as what makes it: a tag for each name, the component that numbers its entities, and
    /// a system named for the scene that spawns them. Every line stays on its number, so errors point at the scene.
    /// </summary>
    public static string Lowered(string label, string text)
    {
        // Most files hold none; one that can't be read is left for the parser to report.
        if (!text.Contains("scene", StringComparison.Ordinal))
            return text;
        XsFile file = FrameParser.ParseFile(label, text, []);
        var built = new System.Text.StringBuilder();
        int done = 0;
        SceneBlockItem[] scenes = [.. file.Items.OfType<SceneBlockItem>()];
        if (scenes.GroupBy(s => s.Name).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new XsError(label, twice.Last().Line, $"there are two scenes called {twice.Key}");
        var uses = new SceneUses(label, scenes);
        foreach (SceneBlockItem scene in scenes)
        {
            built.Append(text, done, scene.At.Start - done);
            // One that only stands in others has nobody to call its system, which would be an error.
            bool part = !scene.Exported && scenes.Any(s => s.Nodes.Any(n => n.Prefab == scene.Name))
                && !file.Tokens.Zip(file.Tokens.Skip(1)).Any(t => t.First.Is(scene.Name) && t.Second.Is("("));
            new Writer(built, scene, uses.Made(scene), text).Write(part, text[scene.At.Start..scene.At.End].Count(c => c == '\n'));
            done = scene.At.End;
        }

        return done == 0 ? text : built.Append(text, done, text.Length - done).ToString();
    }

    private sealed class Writer(System.Text.StringBuilder built, SceneBlockItem scene, IReadOnlyList<SceneMade> roots, string fileText)
    {
        private int _line = scene.Line;
        private int _count;

        public void Write(bool part, int lines)
        {
            string seen = scene.Exported ? "public " : "";
            foreach (SceneNode node in scene.Nodes)
                if (node.Name is { } name)
                    built.Append($"{seen}tag {name}; ");
            built.Append($"component {NumberPrefix}{scene.Name} {{ uint number; uint shape; }}");
            if (!part)
            {
                built.Append($" {seen}void {scene.Name}() {{");
                foreach (SceneMade root in roots)
                    Spawn(root, null);
            }
            Down(scene.Line + lines);
            built.Append(part ? "" : "}");
        }

        private void Spawn(SceneMade node, string? parent)
        {
            string own = $"_scene{_count++}";
            Down(node.Line);
            built.Append(node.Children.Count > 0 ? $" Entity {own} = " : " ")
                .Append(parent is null ? $"cmd.Spawn({node.Prefab}" : $"cmd.SpawnChild({parent}, {node.Prefab}");
            foreach ((_, string text, int line) in node.Members)
            {
                built.Append(',');
                Down(line);
                built.Append(' ').Append(text);
            }

            foreach (string name in node.Names)
                built.Append($", {name}");
            if (SceneReactions.MotionComponentFor(node.Reactions, false, fileText) is { } mot)
                built.Append($", {mot}");
            foreach ((string of, int number, uint shape) in node.Numbers)
                built.Append($", {NumberPrefix}{of}({number}, {shape})");
            built.Append(");");
            foreach (SceneMade child in node.Children)
                Spawn(child, own);
        }

        private void Down(int line)
        {
            for (; _line < line; _line++)
                built.Append('\n');
        }
    }
}
