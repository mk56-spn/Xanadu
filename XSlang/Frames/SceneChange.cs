namespace XSlang.Frames;

/// <summary>What a file calls the names of the widgets' modules by (<see cref="SceneKits"/>).</summary>
public sealed class SceneNames
{
    private readonly IReadOnlyDictionary<string, string> _prefixes;

    private SceneNames(string text) => (_prefixes, HasUi) = (SceneKits.Prefixes(text), SceneEdit.Prefix(text, SceneKits.Ui) is not null);

    /// <summary>Whether it uses <c>ui.ui2d</c>: a file that doesn't has no widgets.</summary>
    public bool HasUi { get; }

    public static SceneNames Of(string text) => new(text);

    /// <summary>Code that calls the modules <c>ui</c>, <c>theme</c>, <c>text</c>, <c>slider</c> … as this file does.</summary>
    public string Written(string code) => SceneKits.Written(code, _prefixes);
}

/// <summary>
/// Something done to a scene, its entities named by their keys: made at once in the scene as an editor holds it
/// (<see cref="LiveScene"/>), and later in the source (<see cref="SceneEdit"/>), where the same rules decide.
/// </summary>
public abstract record SceneChange
{
    /// <summary>No entity: the scene itself as a parent, the end as what to go before.</summary>
    public const uint None = uint.MaxValue;

    /// <summary>The scene after it; null, with why, when it can't be done.</summary>
    internal abstract LiveScene? In(LiveScene scene, SceneNames names, out string? refused);

    /// <summary>The source after it. <paramref name="keys"/> are its entities' by number, and are changed with it.</summary>
    internal abstract SceneEdited In(string text, string scene, List<uint> keys);

    /// <summary>Whether it makes up for <paramref name="earlier"/>, done right before it: a drag sets one thing again and again.</summary>
    internal virtual bool Replaces(SceneChange earlier) => false;

    private protected static int Number(List<uint> keys, uint key) => key == None ? -1 : keys.IndexOf(key) is var at and >= 0 ? at : int.MaxValue;

    private protected static LiveScene? Refuse(string why, out string? refused)
    {
        refused = why;
        return null;
    }

    private protected const string Gone = "that widget isn't in the scene any more";
}

/// <summary>One of the palette's widgets put into <paramref name="Parent"/> before its child <paramref name="Before"/>.</summary>
public sealed record PlaceWidget(uint Key, uint Entry, uint Parent, uint Before) : SceneChange
{
    internal override LiveScene? In(LiveScene scene, SceneNames names, out string? refused)
    {
        if (Parent != None && scene.Find(Parent) is null)
            return Refuse(Gone, out refused);
        refused = null;
        LiveNode made = LiveScene.Read($"scene _ {{ {ScenePalette.WidgetOf(Entry, names)} }}")[0].Roots[0];
        return scene.With(made with { Key = Key }, Parent, Before);
    }

    internal override SceneEdited In(string text, string scene, List<uint> keys)
    {
        // By the names it had: a module used from now on is called what it was called before.
        SceneNames names = SceneNames.Of(text);
        text = ScenePalette.KitsOf(Entry).Aggregate(text, SceneKits.Use);
        SceneEdited edit = SceneEdit.Insert(text, scene, Number(keys, Parent), Number(keys, Before), ScenePalette.WidgetOf(Entry, names));
        if (edit.Number >= 0)
            keys.Insert(edit.Number, Key);
        return edit;
    }
}

/// <summary>An entity taken out, with everything in it.</summary>
public sealed record RemoveWidget(uint Key) : SceneChange
{
    internal override LiveScene? In(LiveScene scene, SceneNames names, out string? refused)
    {
        if (scene.Find(Key) is null)
            return Refuse(Gone, out refused);
        refused = null;
        return scene.Changed(Key, _ => null);
    }

    internal override SceneEdited In(string text, string scene, List<uint> keys)
    {
        int number = Number(keys, Key), size = SceneEdit.SizeOf(text, scene, number);
        SceneEdited edit = SceneEdit.Remove(text, scene, number);
        if (edit.Text is not null)
            keys.RemoveRange(number, size);
        return edit;
    }
}

/// <summary>An entity moved, with everything in it, into <paramref name="Parent"/> before its child <paramref name="Before"/>.</summary>
public sealed record MoveWidget(uint Key, uint Parent, uint Before) : SceneChange
{
    internal override LiveScene? In(LiveScene scene, SceneNames names, out string? refused)
    {
        if (scene.Find(Key) is not { } node || Parent != None && scene.Find(Parent) is null)
            return Refuse(Gone, out refused);
        if (node.Tree.Any(n => n.Key == Parent || n.Key == Before))
            return Refuse("a widget can't go inside itself", out refused);
        refused = null;
        return scene.Changed(Key, _ => null).With(node, Parent, Before);
    }

    internal override SceneEdited In(string text, string scene, List<uint> keys)
    {
        int number = Number(keys, Key), size = SceneEdit.SizeOf(text, scene, number);
        SceneEdited edit = SceneEdit.Move(text, scene, number, Number(keys, Parent), Number(keys, Before));
        if (edit.Text is null)
            return edit;
        List<uint> moved = keys.GetRange(number, size);
        keys.RemoveRange(number, size);
        keys.InsertRange(edit.Number, moved);
        return edit;
    }
}

/// <summary>An entity copied, with everything in it, right after it: a copy's key is its original's xor <paramref name="Page"/>, and it has no name.</summary>
public sealed record CopyWidget(uint Key, uint Page) : SceneChange
{
    internal override LiveScene? In(LiveScene scene, SceneNames names, out string? refused)
    {
        if (scene.Find(Key) is not { } node)
            return Refuse(Gone, out refused);
        refused = null;
        IReadOnlyList<LiveNode> beside = scene.ParentOf(Key)?.Children ?? scene.Roots;
        uint next = beside.SkipWhile(n => n.Key != Key).Skip(1).FirstOrDefault()?.Key ?? None;
        return scene.With(Copy(node), scene.ParentOf(Key)?.Key ?? None, next);

        LiveNode Copy(LiveNode n) => n with { Key = n.Key ^ Page, Name = null, Children = [.. n.Children.Select(Copy)] };
    }

    internal override SceneEdited In(string text, string scene, List<uint> keys)
    {
        int number = Number(keys, Key), size = SceneEdit.SizeOf(text, scene, number);
        SceneEdited edit = SceneEdit.Duplicate(text, scene, number);
        if (edit.Text is not null)
            keys.InsertRange(edit.Number, [.. keys.GetRange(number, size).Select(k => k ^ Page)]);
        return edit;
    }
}

/// <summary>A change of one entity's own members, by the same edit in the document and in the source.</summary>
public abstract record MemberChange(uint Key) : SceneChange
{
    private protected abstract SceneEdited Edit(string text, string scene, int number);

    internal override LiveScene? In(LiveScene scene, SceneNames names, out string? refused)
    {
        if (scene.Find(Key) is not { } node)
            return Refuse(Gone, out refused);
        return node.With(alone => Edit(alone, "_", 0), out refused) is { } changed ? scene.Changed(Key, _ => changed with { Children = node.Children }) : null;
    }

    internal override SceneEdited In(string text, string scene, List<uint> keys) => Edit(text, scene, Number(keys, Key));
}

/// <summary>
/// <paramref name="Member"/>, as the file writes it, in place of the entity's own of that type or added to it.
/// <paramref name="For"/> are other types it takes the place of: a function that made the same component.
/// </summary>
public sealed record PutMember(uint Key, string Member, params string[] For) : MemberChange(Key)
{
    internal override bool Replaces(SceneChange earlier) =>
        earlier is PutMember put && put.Key == Key && (Typed(put.Member) == Typed(Member) || For.Contains(Typed(put.Member)));

    private static string Typed(string member) => SceneEdit.Bare(member.Split('(')[0]);

    private protected override SceneEdited Edit(string text, string scene, int number) => SceneEdit.Put(text, scene, number, Member, For);
}

/// <summary>The entity's own member of a type taken out; nothing when it has none.</summary>
public sealed record DropMember(uint Key, string Type) : MemberChange(Key)
{
    private protected override SceneEdited Edit(string text, string scene, int number) => SceneEdit.Drop(text, scene, number, Type);
}

/// <summary>
/// One field of a component set, only its numbers replaced (<see cref="SceneSource"/>). <paramref name="Else"/>, the whole
/// component, is written where the entity has none of its own or its value is worked out; without one that is refused.
/// </summary>
public sealed record SetField(uint Key, string Component, IReadOnlyList<string> Fields, int Field, IReadOnlyList<double> Value, string? Else = null) : MemberChange(Key)
{
    internal override bool Replaces(SceneChange earlier) => earlier is SetField set && (set.Key, set.Component, set.Field) == (Key, Component, Field);

    private protected override SceneEdited Edit(string text, string scene, int number)
    {
        SceneWrite write = SceneSource.Set(text, scene, number, null, Component, Fields, Field, [.. Value]);
        return write.Text is null && Else is not null ? SceneEdit.Put(text, scene, number, Else) : new SceneEdited(write.Text, write.Refused, number);
    }
}

/// <summary>
/// One field of a component written as <paramref name="Written"/>, code or a number, whatever the source had for it.
/// <paramref name="Whole"/>, the whole component, is written where the entity has none of its own.
/// </summary>
public sealed record SetArgument(uint Key, string Component, IReadOnlyList<string> Fields, int Field, string Written, string Whole) : MemberChange(Key)
{
    internal override bool Replaces(SceneChange earlier) => earlier is SetArgument set && (set.Key, set.Component, set.Field) == (Key, Component, Field);

    private protected override SceneEdited Edit(string text, string scene, int number) =>
        SceneSource.Write(text, scene, number, Component, Fields, Field, Written) is { } edited ? new SceneEdited(edited, null, number) : SceneEdit.Put(text, scene, number, Whole);
}

/// <summary>An entity named, which is a tag the code finds it by, or its name taken with an empty one.</summary>
public sealed record NameWidget(uint Key, string Name) : SceneChange
{
    internal override LiveScene? In(LiveScene scene, SceneNames names, out string? refused)
    {
        if (scene.Find(Key) is null)
            return Refuse(Gone, out refused);
        refused = SceneEdit.Unfit(Name, scene.Name, scene.Nodes.Where(n => n.Key != Key).Select(n => n.Name));
        return refused is null ? scene.Changed(Key, n => n with { Name = Name.Length > 0 ? Name : null }) : null;
    }

    internal override SceneEdited In(string text, string scene, List<uint> keys) => SceneEdit.Rename(text, scene, Number(keys, Key), Name);
}

/// <summary>A module the changes after it name (<see cref="SceneKits"/>), used in the file.</summary>
public sealed record UseModule(string Module) : SceneChange
{
    internal override LiveScene? In(LiveScene scene, SceneNames names, out string? refused)
    {
        refused = null;
        return scene;
    }

    internal override SceneEdited In(string text, string scene, List<uint> keys) => new(SceneKits.Use(text, Module), null, -1);

    internal override bool Replaces(SceneChange earlier) => Equals(earlier);
}
