using System.Text.RegularExpressions;

namespace XSlang.Frames;

/// <summary>What a file calls the names of <c>ui.ui2d</c> (null: it doesn't use it) and <c>ui.theme</c> by (<see cref="SceneEdit.Prefix"/>).</summary>
public readonly record struct SceneNames(string? Ui, string Theme)
{
    public static SceneNames Of(string text) => new(SceneEdit.Prefix(text, "ui.ui2d"), SceneEdit.Prefix(text, "ui.theme") ?? "");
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
        LiveNode made = LiveScene.Read($"scene _ {{ {ScenePalette.Widget(Entry, names.Ui ?? "", names.Theme)} }}")[0].Roots[0];
        return scene.With(made with { Key = Key }, Parent, Before);
    }

    internal override SceneEdited In(string text, string scene, List<uint> keys)
    {
        // What is added has the theme's colours.
        if (SceneEdit.Prefix(text, "ui.theme") is null)
            text = new Regex(@"^([ \t]*using\s+ui\.ui2d\b[^;\n]*;)", RegexOptions.Multiline).Replace(text, "$1\nusing ui.theme;", 1);
        SceneNames names = SceneNames.Of(text);
        SceneEdited edit = SceneEdit.Insert(text, scene, Number(keys, Parent), Number(keys, Before), ScenePalette.Widget(Entry, names.Ui ?? "", names.Theme));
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

/// <summary><paramref name="Member"/>, as the file writes it, in place of the entity's own of that type or added to it.</summary>
public sealed record PutMember(uint Key, string Member) : MemberChange(Key)
{
    private protected override SceneEdited Edit(string text, string scene, int number) => SceneEdit.Put(text, scene, number, Member);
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
    private protected override SceneEdited Edit(string text, string scene, int number)
    {
        SceneWrite write = SceneSource.Set(text, scene, number, null, Component, Fields, Field, [.. Value]);
        return write.Text is null && Else is not null ? SceneEdit.Put(text, scene, number, Else) : new SceneEdited(write.Text, write.Refused, number);
    }
}
