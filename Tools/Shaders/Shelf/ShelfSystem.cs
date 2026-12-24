using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The stacks the tool knows (<see cref="ShelvedStack"/> entities), kept in step with the disk
/// (<see cref="IShaderStackStore"/>) and the grid: made, renamed, moved and deleted here, the disk first, and the
/// one to edit picked by moving <see cref="Selected"/>. It hears the explorer's and the search's wishes
/// (<see cref="OpenStack"/>, <see cref="MakeStack"/>, …) and the grid's presses while the UI runs, and does them in
/// its own update; nothing while the docs cover the tool. A refusal from the disk is said on the bar.
/// </summary>
internal sealed class ShelfSystem : BaseSystem, IDisposable
{
    private static IShaderStackStore Store => ShaderStacks.Store;

    private readonly EntityStore _store;
    private readonly ShaderGrid _grid;
    private readonly ShaderToolLayout _ui;
    private readonly IDisposable _presses;
    private readonly Entity _explorer;

    /// <summary>What was asked while the UI ran, done in the update.</summary>
    private readonly List<Action> _requested = [];

    /// <summary>The store's <see cref="IShaderStackStore.Changes"/> as last read, when it last moved, and whether the shelf has caught up.</summary>
    private int _diskSeen;
    private long _diskMoved;
    private bool _diskPending;

    /// <summary>How long the disk must stay still before the shelf reads it: a move outside the tool lands as several events.</summary>
    private const long SettleMs = 200;

    /// <summary>Lists every stack under the root, and <paramref name="open"/> too when it is a stack elsewhere (a doc shader); that one, or the first, is open.</summary>
    public ShelfSystem(EntityStore store, ShaderGrid grid, ShaderToolLayout ui, Entity explorer, string? open)
    {
        (_store, _grid, _ui, _explorer) = (store, grid, ui, explorer);
        Entity places = store.CreateEntity(new ShaderPlaces(Store.Places(), Store.Packages()));
        foreach (ShaderPlace place in places.GetComponent<ShaderPlaces>().Value)
        {
            if (place.Stack)
                Add(place.Path);
        }
        if (open is not null && !open.StartsWith(Store.Root + "/", StringComparison.Ordinal) && Store.IsStack(open))
            Add(open);

        List<Entity> stacks = Shelf.All(store);
        List<Entity> named = open is null ? [] : Shelf.Named(store, open);
        Found = named.Count == 1;
        (Found ? named[0] : stacks[0]).AddTag<Selected>();
        if (open is not null && !Found)
            Console.Error.WriteLine(named.Count == 0
                ? $"--open={open}: no shader has that name. Pick a project in the window."
                : $"--open={open} fits {named.Count} shaders; name one: {string.Join(", ", named.ConvertAll(Shelf.ShortName))}");

        foreach (Entity panel in (Entity[])[explorer, places])
        {
            panel.AddSignalHandler<OpenStack>(signal => _requested.Add(() => Open(Shelf.Stack(_store, signal.Event.Path))));
            panel.AddSignalHandler<MakeStack>(signal => _requested.Add(() => Make(signal.Event.Folder, signal.Event.Screen)));
            panel.AddSignalHandler<MakeFolder>(signal => _requested.Add(() => MakeFolder(signal.Event.Folder)));
            panel.AddSignalHandler<RenamePlace>(signal => _requested.Add(() =>
                Move(signal.Event.Path, $"{ShaderStacks.FolderOf(signal.Event.Path)}/{signal.Event.Name}")));
            panel.AddSignalHandler<MovePlace>(signal => _requested.Add(() =>
                Move(signal.Event.Path, $"{signal.Event.Into}/{ShaderStacks.NameOf(signal.Event.Path)}")));
            panel.AddSignalHandler<DeletePlace>(signal => _requested.Add(() => Delete(signal.Event.Path)));
        }
        _diskSeen = Store.Changes;
        _presses = UiCommandEvents.OnPressed<GridCommand>(store, (command, _, pressed) => _requested.Add(() => GridPressed(command, pressed)));
    }

    /// <summary>Whether <c>--open=</c> named one stack, which is the one open.</summary>
    public bool Found { get; }

    public void Dispose() => _presses.Dispose();

    protected override void OnUpdateGroup()
    {
        if (Session.Of(_store).Tags.Has<Covered>())
            return;

        if (_grid.TakeMenuPick() is { } pick)
        {
            if (pick.Item == ShaderGrid.Rename)
                _grid.BeginRename(pick.Stack);
            else
                Delete(Shelf.PathOf(pick.Stack));
        }
        if (_grid.Renamed() is { } renamed)
            Move(Shelf.PathOf(renamed.Stack), $"{ShaderStacks.FolderOf(Shelf.PathOf(renamed.Stack))}/{renamed.Typed}");

        Action[] requested = [.. _requested];
        _requested.Clear();
        foreach (Action action in requested)
            action();

        if (DiskSettled())
            FromDisk();
    }

    /// <summary>True once, when the disk has changed and then stayed still for <see cref="SettleMs"/>.</summary>
    private bool DiskSettled()
    {
        int changes = Store.Changes;
        long now = Environment.TickCount64;
        if (changes != _diskSeen)
            (_diskSeen, _diskMoved, _diskPending) = (changes, now, true);
        if (!_diskPending || now - _diskMoved < SettleMs)
            return false;
        _diskPending = false;
        return true;
    }

    /// <summary>
    /// The shelf in step with a disk changed from outside the tool: a stack made there is added, one moved or deleted
    /// there goes, and when the open one goes the first left opens.
    /// </summary>
    private void FromDisk()
    {
        Reread();
        var shelved = new HashSet<string>(StringComparer.Ordinal);
        List<Entity> gone = [];
        foreach (Entity stack in Shelf.All(_store))
        {
            shelved.Add(Shelf.PathOf(stack));
            if (!Store.IsStack(Shelf.PathOf(stack)))
                gone.Add(stack);
        }
        foreach (ShaderPlace place in Shelf.Places(_store).GetComponent<ShaderPlaces>().Value)
        {
            if (place.Stack && !shelved.Contains(place.Path))
                Add(place.Path);
        }
        Drop(gone);
    }

    private void GridPressed(GridCommand command, Entity pressed)
    {
        switch (command)
        {
            case GridCommand.Pick: Open(ShaderGrid.StackOf(pressed)); break;
            case GridCommand.New: Make(Store.Root, screen: false); break;
        }
        CloseGrid();
    }

    /// <summary>Hides the grid, the keys back with the code.</summary>
    public void CloseGrid()
    {
        _grid.Show(false);
        Session.Code(_store)?.Focus();
    }

    /// <summary>Makes <paramref name="stack"/> the one edited; the session follows.</summary>
    private void Open(Entity stack)
    {
        if (stack.IsNull || stack.Tags.Has<Selected>())
            return;
        Shelf.Open(_store).RemoveTag<Selected>();
        stack.AddTag<Selected>();
    }

    private Entity Add(string path)
    {
        Entity stack = _store.CreateEntity(new Name(path), Tags.Get<ShelvedStack>());
        _grid.Add(stack);
        return stack;
    }

    /// <summary>The disk read again: what the explorer and the search list.</summary>
    private void Reread() => Shelf.Places(_store).GetComponent<ShaderPlaces>() = new ShaderPlaces(Store.Places(), Store.Packages());

    /// <summary>
    /// A new stack in <paramref name="folder"/>, opened; marked <see cref="JustMade"/> so it becomes the game. Its row
    /// in the explorer starts with its name to type (<see cref="NameNew"/>), as a new folder's does; not a screen's, made
    /// in the UI section, where the explorer doesn't show.
    /// </summary>
    private void Make(string folder, bool screen)
    {
        if (Succeeded(Store.MakeStack(folder, out string path, screen)))
            return;
        Reread();
        Entity stack = Add(path);
        stack.AddTag<JustMade>();
        Open(stack);
        if (!screen)
            _explorer.EmitSignal(new NameNew(path));
    }

    private void MakeFolder(string folder)
    {
        string path = Store.FreePath(folder, "new_folder");
        if (Succeeded(Store.MakeFolder(folder, ShaderStacks.NameOf(path))))
            return;
        Reread();
        _explorer.EmitSignal(new NameNew(path));
    }

    /// <summary>
    /// Moves a stack or a folder; every stack under it keeps its entity, its edits and its card. In the Spine the disk
    /// rewrites the modules' names and every use of them, and the edits follow (<see cref="FollowEdits"/>). The open
    /// one opens again at its new path, or on its rewritten files.
    /// </summary>
    private void Move(string from, string to)
    {
        if (from == to)
            return;
        List<Entity> under = Shelf.Under(_store, from);
        Session.Of(_store).EmitSignal(new SettleFiles());
        SpineMove? spine = SpineMove.Between(from, to, folder: !Store.IsStack(from));
        if (Succeeded(Store.Move(from, to)))
            return;
        foreach (Entity stack in under)
        {
            // Set, not changed in place: the path is indexed.
            stack.AddComponent(new Name(to + Shelf.PathOf(stack)[from.Length..]));
            ShaderGrid.Retarget(stack);
        }
        Entity session = Session.Of(_store);
        bool rewritten = spine is { } move && FollowEdits(move, Session.Stack(session));
        Reread();
        if (rewritten || under.Contains(Session.Stack(session)))
            Session.Close(session);
    }

    /// <summary>
    /// The Spine stacks' unsaved edits after a move, as the disk was rewritten (<see cref="SpineMove.Rewrite"/>): a
    /// moved module's file under its new name and <c>module</c> line, every <c>use</c> of it naming the new place.
    /// True when the open stack's files changed, edited or saved, so its editor opens again on them.
    /// </summary>
    private bool FollowEdits(SpineMove move, Entity open)
    {
        bool touched = false;
        foreach (Entity stack in Shelf.All(_store))
        {
            if (!ShaderProjects.InSpine(Shelf.PathOf(stack)))
                continue;
            if (StackFiles.Of(stack, FilesState.Edited) is { } edited && Moved(edited, move) is { } followed)
            {
                stack.AddRelation(new StackFiles(FilesState.Edited, followed));
                touched |= stack == open;
            }
            else if (stack == open && StackFiles.Of(stack, FilesState.Saved) is { } saved)
                touched |= Moved(saved, move) is not null;
        }
        return touched;
    }

    /// <summary>Files after a move; null when it changes none of them.</summary>
    private static List<StackFile>? Moved(List<StackFile> files, SpineMove move)
    {
        List<StackFile> moved = [.. files.Select(file => new StackFile(move.MapFile(file.Name) ?? file.Name, move.Rewrite(file.Text)))];
        return moved.SequenceEqual(files) ? null : moved;
    }

    /// <summary>Deletes a stack or a folder and every stack in it; when the open one goes, the first left opens.</summary>
    private void Delete(string path)
    {
        List<Entity> under = Shelf.Under(_store, path);
        if (Succeeded(Store.Delete(path)))
            return;
        Drop(under);
        Reread();
    }

    /// <summary>Takes stacks off the shelf and the grid; when the open one goes, the first left in its folder opens (else the first).</summary>
    private void Drop(List<Entity> stacks)
    {
        if (stacks.Count == 0)
            return;
        Entity opened = stacks.Find(stack => stack.Tags.Has<Selected>());
        bool open = !opened.IsNull;
        string near = open ? ShaderStacks.FolderOf(Shelf.PathOf(opened)) : "";
        Entity session = Session.Of(_store);
        if (stacks.Contains(Session.Stack(session)))
            Session.Close(session);
        foreach (Entity stack in stacks)
        {
            ShaderGrid.Remove(stack);
            stack.DeleteEntity();
        }
        if (!open || Shelf.All(_store) is not [var first, ..] left)
            return;
        Entity next = left.Find(stack => ShaderStacks.FolderOf(Shelf.PathOf(stack)) == near);
        (next.IsNull ? first : next).AddTag<Selected>();
    }

    /// <summary>Says the disk's refusal on the bar; true when there was one.</summary>
    private bool Succeeded(string? error)
    {
        if (error is not null)
            _ui.ShowRefusal("not done: " + error);
        return error is not null;
    }
}
