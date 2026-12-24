using System.Globalization;
using System.Text.RegularExpressions;

namespace XSlang.Frames;

/// <summary>What an edit of a scene's entities came to: the new text and the edited entity's number in it (-1: it is gone), or why the source was left alone.</summary>
public readonly record struct SceneEdited(string? Text, string? Refused, int Number);

/// <summary>
/// Edits which entities a <c>scene</c> block holds, in its source: one put in, taken out, moved into another, copied or
/// named. Everything else keeps its text, comments and spacing; an entity moves with the comment lines right above it.
/// Entities are given by their numbers (<see cref="SceneBlockItem.Nodes"/>). A single value is <see cref="SceneSource"/>'s.
/// </summary>
public static class SceneEdit
{
    private const int Step = 4;

    /// <summary>An entity's own text, its lines indented from 0, and where its prefab's name starts in it.</summary>
    private readonly record struct Cut(string Text, int Head);

    /// <summary>Puts <paramref name="entity"/> into <paramref name="parent"/> (-1: the scene itself), before its child <paramref name="before"/> (-1: last).</summary>
    public static SceneEdited Insert(string text, string scene, int parent, int before, string entity) =>
        Insert(text, scene, parent, before, new Cut(entity.ReplaceLineEndings("\n").TrimEnd(), 0));

    private static SceneEdited Insert(string text, string scene, int parent, int before, Cut entity)
    {
        if (Read(text, scene) is not var (file, block, nodes))
            return Unread(scene);
        if (parent >= nodes.Count || before >= nodes.Count)
            return new(null, "that entity isn't in the scene any more", -1);
        int at, indent;
        string lead = "", tail = "\n";
        if (before >= 0)
        {
            (at, _, bool alone) = Lines(text, file.Tokens, nodes[before]);
            indent = IndentAt(text, file.Tokens[nodes[before].From].Start);
            if (!alone)
                (lead, tail) = ("\n" + new string(' ', indent += Step), "\n" + new string(' ', indent));
        }
        else
        {
            int close = parent < 0 ? block.At.End - 1 : file.Tokens[nodes[parent].Close].Start;
            int line = LineStart(text, close);
            indent = IndentAt(text, close) + Step;
            if (text[line..close].Trim().Length == 0)
                at = line;
            else
                (at, lead, tail) = (close, "\n", "\n" + new string(' ', indent - Step));
        }

        string pad = new(' ', indent);
        string[] lines = entity.Text.Split('\n');
        // An insertion before an entity on a line of its own has its first line indented here; one in the middle of a line by its lead.
        bool led = lead.Length > 1;
        string body = string.Join('\n', lines.Select((l, i) => l.Length == 0 || i == 0 && led ? l : pad + l));
        int linesBefore = entity.Text.AsSpan(0, entity.Head).Count('\n');
        int head = at + lead.Length + entity.Head + (led ? linesBefore : linesBefore + 1) * indent
            - (entity.Text[..entity.Head].Split('\n').SkipLast(1).Count(l => l.Length == 0) * indent);
        string written = $"{text[..at]}{lead}{body}{tail}{text[at..]}";
        return new(written, null, NumberAt(written, scene, head));
    }

    /// <summary>Takes the entity out, with everything in it. The number is its parent's.</summary>
    public static SceneEdited Remove(string text, string scene, int number)
    {
        if (Read(text, scene) is not var (file, _, nodes))
            return Unread(scene);
        if (number < 0 || number >= nodes.Count)
            return new(null, "that entity isn't in the scene any more", -1);
        (int from, int to, _) = Lines(text, file.Tokens, nodes[number]);
        return new(text[..from] + text[to..], null, ParentOf(nodes, number));
    }

    /// <summary>Moves the entity, with everything in it, into <paramref name="parent"/> (-1: the scene itself) before its child <paramref name="before"/> (-1: last).</summary>
    public static SceneEdited Move(string text, string scene, int number, int parent, int before)
    {
        if (Read(text, scene) is not var (file, _, nodes))
            return Unread(scene);
        if (number < 0 || number >= nodes.Count)
            return new(null, "that entity isn't in the scene any more", -1);
        int size = nodes[number].Tree.Count();
        if (Within(parent) || Within(before))
            return new(null, "an entity can't go inside itself", number);
        Cut cut = Taken(text, file.Tokens, nodes[number]);
        return Insert(Remove(text, scene, number).Text!, scene, Left(parent), Left(before), cut);

        bool Within(int n) => n >= number && n < number + size;
        int Left(int n) => n >= number + size ? n - size : n;
    }

    /// <summary>
    /// Copies the entity, with everything in it, right after it. A name is a tag, which only one entity of a scene has, so
    /// the copies have none: a copy adds nothing to the program but itself.
    /// </summary>
    public static SceneEdited Duplicate(string text, string scene, int number)
    {
        if (Read(text, scene) is not var (file, _, nodes))
            return Unread(scene);
        if (number < 0 || number >= nodes.Count)
            return new(null, "that entity isn't in the scene any more", -1);
        SceneNode node = nodes[number];
        int next = number + node.Tree.Count(), parent = ParentOf(nodes, number);
        string unnamed = text;
        foreach (SceneNode named in node.Tree.Where(n => n.Name is not null).Reverse())
            unnamed = unnamed[..file.Tokens[named.Open - 2].End] + unnamed[file.Tokens[named.Open - 1].End..];
        (XsFile File, SceneBlockItem Block, List<SceneNode> Nodes) read = Read(unnamed, scene)!.Value;
        return Insert(text, scene, parent, next < nodes.Count && ParentOf(nodes, next) == parent ? next : -1, Taken(unnamed, read.File.Tokens, read.Nodes[number]));
    }

    /// <summary>How many entities one is, with everything in it; 0 for none of the scene's.</summary>
    internal static int SizeOf(string text, string scene, int number) =>
        Read(text, scene) is var (_, _, nodes) && number >= 0 && number < nodes.Count ? nodes[number].Tree.Count() : 0;

    /// <summary>Names the entity, or takes its name with an empty one.</summary>
    public static SceneEdited Rename(string text, string scene, int number, string name)
    {
        if (Read(text, scene) is not var (file, _, nodes))
            return Unread(scene);
        if (number < 0 || number >= nodes.Count)
            return new(null, "that entity isn't in the scene any more", -1);
        if (Unfit(name, scene, nodes.Where((_, i) => i != number).Select(n => n.Name)) is { } unfit)
            return new(null, unfit, number);
        SceneNode node = nodes[number];
        int from = node.Name is null ? file.Tokens[node.Open - 1].End : file.Tokens[node.Open - 2].End;
        return new($"{text[..from]}{(name.Length > 0 ? " " + name : "")} {text[file.Tokens[node.Open].Start..]}", null, number);
    }

    /// <summary>Why an entity can't have a name beside <paramref name="others"/>; null when it can.</summary>
    internal static string? Unfit(string name, string scene, IEnumerable<string?> others) => name.Length == 0 ? null
        : !Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]*$") ? $"'{name}' can't be a name: letters, digits and _, a letter first"
        : name == scene || others.Contains(name) ? $"{scene} already has a {name}" : null;

    /// <summary>
    /// Writes <paramref name="member"/> (<c>ui.Position(…)</c>) in place of the entity's own of that type, or of one of
    /// <paramref name="or"/>, or after its last member.
    /// </summary>
    public static SceneEdited Put(string text, string scene, int number, string member, params string[] or)
    {
        if (Read(text, scene) is not var (file, _, nodes))
            return Unread(scene);
        if (number < 0 || number >= nodes.Count)
            return new(null, "that entity isn't in the scene any more", -1);
        SceneNode node = nodes[number];
        IReadOnlyList<Token> tokens = file.Tokens;
        if (or.Prepend(member.Split('(')[0]).Select(type => MemberOf(node, type)).FirstOrDefault(m => m is not null) is { } own)
            return new(text[..tokens[own.From].Start] + member + text[tokens[own.To - 1].End..], null, number);
        int at = node.Members.Count > 0 ? tokens[node.Members[^1].To].End : tokens[node.Open].End;
        string lead = tokens[node.Open].Line == tokens[node.Close].Line ? " " : "\n" + new string(' ', IndentAt(text, tokens[node.From].Start) + Step);
        return new($"{text[..at]}{lead}{member};{text[at..]}", null, number);
    }

    /// <summary>Takes the entity's own component of a type out; nothing when it has none.</summary>
    public static SceneEdited Drop(string text, string scene, int number, string type)
    {
        if (Read(text, scene) is not var (file, _, nodes))
            return Unread(scene);
        if (number < 0 || number >= nodes.Count || MemberOf(nodes[number], type) is not { } own)
            return new(text, null, number);
        int from = file.Tokens[own.From].Start, to = file.Tokens[own.To].End, line = LineStart(text, from), end = LineEnd(text, to);
        bool alone = text[line..from].Trim().Length == 0 && text[to..end].Trim().Length == 0;
        return new(alone ? text[..line] + text[Math.Min(end + 1, text.Length)..] : text[..from] + text[to..].TrimStart(' '), null, number);
    }

    /// <summary>The entity's own member of a type, whatever its module is called there; null for one from its prefab.</summary>
    public static SceneMember? MemberOf(SceneNode node, string type) => node.Members.FirstOrDefault(m => Bare(m.Type) == Bare(type));

    /// <summary>The number of an entity's parent; -1 at the scene's top.</summary>
    public static int ParentOf(IReadOnlyList<SceneNode> nodes, int number)
    {
        for (int i = number - 1; i >= 0; i--)
            if (nodes[i].Children.Contains(nodes[number], ReferenceEqualityComparer.Instance))
                return i;
        return -1;
    }

    /// <summary>What <paramref name="text"/> calls the types of <paramref name="module"/> by: <c>ui.</c>, or nothing; null when it doesn't use it.</summary>
    public static string? Prefix(string text, string module)
    {
        Match used = Regex.Match(text, $@"^[ \t]*using\s+{Regex.Escape(module)}(?:\s+as\s+(\w+))?\s*;", RegexOptions.Multiline);
        return !used.Success ? null : used.Groups[1].Success ? used.Groups[1].Value + "." : "";
    }

    /// <summary>A number as the source has it.</summary>
    public static string Written(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static (XsFile File, SceneBlockItem Block, List<SceneNode> Nodes)? Read(string text, string scene)
    {
        try
        {
            XsFile file = FrameParser.ParseFile(scene, text, []);
            return file.Items.OfType<SceneBlockItem>().FirstOrDefault(s => s.Name == scene) is { } block ? (file, block, [.. block.Nodes]) : null;
        }
        catch (XsError)
        {
            return null;
        }
    }

    private static SceneEdited Unread(string scene) => new(null, $"scene {scene} can't be read: fix the code first", -1);

    /// <summary>The entity's text and the comment lines right above it: whole lines when nothing else is on them.</summary>
    private static (int From, int To, bool Alone) Lines(string text, IReadOnlyList<Token> tokens, SceneNode node)
    {
        int from = tokens[node.From].Start, to = tokens[node.Close].End, line = LineStart(text, from), end = LineEnd(text, to);
        string after = text[to..end].Trim();
        if (text[line..from].Trim().Length > 0 || after.Length > 0 && !after.StartsWith("//", StringComparison.Ordinal))
            return (from, to, false);
        while (line > 0 && LineStart(text, line - 1) is var above && text[above..(line - 1)].TrimStart().StartsWith("//", StringComparison.Ordinal))
            line = above;
        return (line, Math.Min(end + 1, text.Length), true);
    }

    private static Cut Taken(string text, IReadOnlyList<Token> tokens, SceneNode node)
    {
        (int from, int to, _) = Lines(text, tokens, node);
        int indent = IndentAt(text, tokens[node.From].Start), start = tokens[node.From].Start;
        // Only the first line of an entity in the middle of a line has no indent of its own.
        string Outdented(string part) => string.Join('\n', part.Split('\n').Select(l => l[Math.Min(indent, l.Length - l.TrimStart(' ').Length)..]));
        return new Cut(Outdented(text[from..to].TrimEnd('\n')), Outdented(text[from..start]).Length);
    }

    private static int NumberAt(string text, string scene, int head) => Read(text, scene) is var (file, _, nodes) ? nodes.FindIndex(n => file.Tokens[n.From].Start == head) : -1;

    /// <summary>A type's own name, without what the file calls its module by.</summary>
    internal static string Bare(string type) => type[(type.LastIndexOf('.') + 1)..];
    private static int LineStart(string text, int at) => at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;
    private static int LineEnd(string text, int at) => text.IndexOf('\n', at) is var end and >= 0 ? end : text.Length;
    private static int IndentAt(string text, int at) => LineStart(text, at) is var line ? text[line..].TakeWhile(c => c == ' ').Count() : 0;
}
