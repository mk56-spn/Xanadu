using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Systems;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>The commands the explorer's own buttons carry.</summary>
internal enum ExplorerCommand { NewStack, NewFolder, NewFile }

/// <summary>
/// The IDE's side menu: every folder and stack of the shader folders as one tree, the open stack opened out to its
/// files (and their folders). A filter over it narrows the tree to the names holding what is typed. Pressing a stack
/// opens it, a file of the open stack shows it in the code. A folder or stack row's right-click menu makes a stack or a
/// folder in it, renames it in place or deletes it (asked first); a file row's adds a file to the stack, renames it or
/// removes it. It changes nothing itself: each wish is a signal on <see cref="Entity"/> (<see cref="OpenStack"/>,
/// <see cref="OpenStackFile"/>, <see cref="MakeStack"/>, <see cref="MakeFolder"/>, <see cref="RenamePlace"/>,
/// <see cref="DeletePlace"/>, <see cref="MakeStackFile"/>, <see cref="RenameStackFile"/>, <see cref="RemoveStackFile"/>) for its
/// owner, who changes the disk and shows it again. Unsaved stacks carry a dot, up through their folders. Hovering a stack
/// shows its path over a picture of it (its look given to <see cref="Show"/>: the grid's thumbnail). With a project open
/// (<see cref="ShaderProject"/>, like a solution), the tree holds only it: its own packages at the top, each package's
/// folder named for its package, then DEPENDENCIES, the packages it uses.
/// </summary>
internal sealed class WorkspaceExplorer : IDisposable
{
    private const float RowHeight = 24, Indent = 14;

    /// <summary>The narrowest the tree gets; wider panels stretch its rows.</summary>
    private const float TreeLeast = 220;

    /// <summary>The narrowest the explorer's panel gets: the tree and the column's padding.</summary>
    public const float Least = TreeLeast + UiMetrics.Space.Xs * 2;

    /// <summary>Between a stack's path and one of its files' names in a row's id.</summary>
    private const string InStack = "//";

    private const string Unsaved = " •";

    /// <summary>The row the open project's dependencies hang under.</summary>
    private const string DepsId = "deps:";

    private static readonly MenuItem[] FolderMenu = [new("NEW STACK"), new("NEW FOLDER"), new("RENAME")];
    private const int NewStackItem = 0, NewFolderItem = 1, RenameItem = 2, DeleteItem = 3;

    private static readonly MenuItem[] FileMenu = [new("NEW FILE"), new("RENAME")];
    private const int NewFileItem = 0, RenameFileItem = 1, RemoveFileItem = 2;

    private readonly UiNode _column, _rename, _filter;
    private readonly UiBuilder _builder;
    private readonly Entity _tree;
    private readonly IDisposable _presses;
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);
    private readonly HashSet<int> _menus = [];
    private string _open = "", _selected = "";

    /// <summary>What the tree was last built from: the places and files lists are replaced when they change, never edited.</summary>
    private (object? Places, string Open, object? Files, string? OpenFile, string Filter, int Theme) _shown;
    private readonly HashSet<string> _unsavedShown = new(StringComparer.Ordinal);
    private string? _renaming;

    /// <summary>Where the explorer's wishes are emitted.</summary>
    public Entity Entity => _column.Entity;

    public WorkspaceExplorer(UiNode region)
    {
        // The region is the explorer's own stack, not a box around one: every stack is a level the GPU layout waits on.
        _column = region.Grow().Pad(UiMetrics.Space.Xs).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch);
        UiNode head = _column.Row().Height(RowHeight).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Center);
        // No title: the strip's lit EX says which panel this is, and the three buttons need the width.
        Button(head, "+ STACK", ExplorerCommand.NewStack, "A new stack in the folder picked (or the top), from the template, opened");
        Button(head, "+ FOLDER", ExplorerCommand.NewFolder, "A new folder in the folder picked (or the top)");
        Button(head, "+ FILE", ExplorerCommand.NewFile, "A new file in the open stack, of a kind picked from a list");
        _filter = _column.Add(new Field("", UiType.Small, height: UiMetrics.Control.Xs, tip: "Shows only the names holding what is typed")).Node;
        _rename = _column.Add(new Field("", UiType.Small, height: UiMetrics.Control.Xs) { Hidden = true }).Node;
        UiNode rows = _column.Add(new Scroll(grow: 1, stretch: true)).Node;
        _builder = new UiBuilder(region.Entity.Store, HostPlatform.Visuals).Use(rows.Entity);
        _tree = _builder.Tree(TreeLeast, RowHeight, Indent);
        _tree.OnSelected(Picked);
        _presses = UiCommandEvents.OnPressed<ExplorerCommand>(region.Entity.Store, (command, press, _) =>
        {
            if (press.Owner == _column.Entity)
                Pressed(command);
        });
    }

    private void Button(UiNode head, string label, ExplorerCommand command, string tip) =>
        head.Button(label, UiType.Small).Quiet().Height(RowHeight).Tooltip(tip).With(UiCommand.Of(command, owner: _column.Entity));

    private void Pressed(ExplorerCommand command)
    {
        switch (command)
        {
            case ExplorerCommand.NewStack: _column.Entity.EmitSignal(new MakeStack(Folder(_selected))); break;
            case ExplorerCommand.NewFolder: _column.Entity.EmitSignal(new MakeFolder(Folder(_selected))); break;
            case ExplorerCommand.NewFile: _column.Entity.EmitSignal(new MakeStackFile()); break;
        }
    }

    /// <summary>The folder a new thing goes in, for the row picked: a folder itself, a stack's folder, else the top.</summary>
    private string Folder(string id) =>
        id.Length == 0 || id.Contains(InStack) ? ShaderStacks.Store.Root
        : _places.TryGetValue(id, out bool stack) && stack ? ShaderStacks.FolderOf(id) : id;

    /// <summary>The places last shown, by path: true for a stack.</summary>
    private Dictionary<string, bool> _places = [];

    private void Picked(string id)
    {
        _selected = id;
        if (id.IndexOf(InStack, StringComparison.Ordinal) is >= 0 and int at)
        {
            string name = id[(at + InStack.Length)..];
            if (!name.EndsWith('/'))
                _column.Entity.EmitSignal(new OpenStackFile(name));
        }
        else if (TabOf(id) is { } tab)
            _column.Entity.EmitSignal(new OpenStackFile(tab));
        else if (_places.TryGetValue(id, out bool stack) && stack && id != _open)
            _column.Entity.EmitSignal(new OpenStack(id));
    }

    /// <summary>The Spine folder the open file stack's tabs are named from (<c>Assets/Shaders/Spine/</c>); null for a stack folder.</summary>
    private string? _tabRoot;

    /// <summary>A file place's tab in the open stack (a file it uses, or itself); null when it isn't one.</summary>
    private string? TabOf(string id) =>
        _tabRoot is { } root && id.StartsWith(root, StringComparison.Ordinal) && _tabs.Contains(id[root.Length..] + XsStack.Extension)
            ? id[root.Length..] + XsStack.Extension
            : null;

    /// <summary>The open stack's files, by name.</summary>
    private HashSet<string> _tabs = [];

    /// <summary>
    /// The tree of these places, the open stack opened out to its files and the open file picked; built again only when
    /// what it shows changes. <paramref name="unsaved"/> holds the stacks with edits not yet saved, <paramref name="looks"/> the stacks' pictures by path.
    /// </summary>
    public void Show(IReadOnlyList<ShaderPlace> places, string open, IReadOnlyList<FileLook> files, string? openFile, IReadOnlySet<string> unsaved,
        Func<IReadOnlyDictionary<string, Entity>> looks, ShaderProject? project = null, IReadOnlyList<ShaderPackage>? packages = null)
    {
        FollowRename();
        string filter = _filter.Entity.GetComponent<TextField>().Value.Trim();
        if (project is not null && packages is not null)
            places = Scoped(places, project, packages);
        (object?, string, object?, string?, string, int) shown = (_scopedFrom ?? places, open, files, openFile, filter + project?.Name, UiThemes.Version);
        if (shown == _shown && _unsavedShown.SetEquals(unsaved))
            return;
        _shown = shown;
        _unsavedShown.Clear();
        _unsavedShown.UnionWith(unsaved);
        _places = places.ToDictionary(place => place.Path, place => place.Stack);

        var items = new List<UiTreeItem>();
        HashSet<string>? kept = filter.Length == 0 ? null : Matching(places, filter);
        foreach (ShaderPlace place in places)
        {
            if (kept is not null && !kept.Contains(place.Path))
                continue;
            string folder = ShaderStacks.FolderOf(place.Path);
            bool dirty = unsaved.Any(stack => stack == place.Path || stack.StartsWith(place.Path + "/", StringComparison.Ordinal));
            string label = ShaderStacks.NameOf(place.Path) + (place.File ? XsStack.Extension : place.Stack ? "" : "/") + (dirty ? Unsaved : "");
            if (project?.PackageAt(place.Path) is { } package)
            {
                bool own = project.Packages.Contains(package);
                string? above = _places.ContainsKey(folder) ? folder : own ? null : DepsId;
                if (!own && above == DepsId && !items.Exists(item => item.Id == DepsId))
                    items.Add(new UiTreeItem(DepsId, null, "DEPENDENCIES", Tint: UiRole.TextMuted));
                items.Add(new UiTreeItem(place.Path, above, $"[{package.Name}]" + (dirty ? Unsaved : ""), Tint: own ? null : UiRole.TextDim));
                continue;
            }
            items.Add(new UiTreeItem(place.Path, _places.ContainsKey(folder) ? folder : null, label, Tint: place.Stack ? null : UiRole.TextMuted));
        }

        // A stack folder opens out to its files; a file is itself, the files it uses its tabs.
        if (places.Any(place => place.Path == open && !place.File))
            AddFiles(items, open, files);
        _builder.SetTreeItems(_tree, items, showRows: false);
        GiveMenusAndPictures(looks());
        Unfold(items, open, filter.Length > 0);
        UiTreeControl.ShowRows(_tree);
        _tabs = [.. files.Select(file => file.Name)];
        _tabRoot = places.Any(place => place.Path == open && place.File) && files.FirstOrDefault(file =>
            open.EndsWith("/" + file.Name[..^XsStack.Extension.Length], StringComparison.Ordinal)) is { Name: { } entry }
            ? open[..^(entry.Length - XsStack.Extension.Length)]
            : null;
        string picked = _tabRoot is { } tabRoot && openFile is not null ? tabRoot + openFile[..^XsStack.Extension.Length]
            : openFile is null ? open : open + InStack + openFile;
        UiTreeControl.Select(_tree, picked, raiseChanged: false);
        _open = open;
    }

    /// <summary>The places list the scoped one was made from, and that one, so it is made again only when the list or the project changes.</summary>
    private object? _scopedFrom;
    private (object? From, ShaderProject? Project, IReadOnlyList<ShaderPlace> Places) _scoped;

    /// <summary>The places the project holds: its own packages' first, then its dependencies' (so they come after in the tree).</summary>
    private IReadOnlyList<ShaderPlace> Scoped(IReadOnlyList<ShaderPlace> places, ShaderProject project, IReadOnlyList<ShaderPackage> packages)
    {
        _scopedFrom = places;
        if (ReferenceEquals(_scoped.From, places) && _scoped.Project == project)
            return _scoped.Places;
        List<ShaderPlace> held = [.. places.Where(place => project.Holds(place.Path, packages))];
        List<ShaderPlace> scoped = [.. held.Where(place => project.Owns(place.Path, packages)), .. held.Where(place => !project.Owns(place.Path, packages))];
        _scoped = (places, project, scoped);
        return scoped;
    }

    /// <summary>The places whose name holds <paramref name="filter"/>, and every folder above them.</summary>
    private static HashSet<string> Matching(IReadOnlyList<ShaderPlace> places, string filter)
    {
        var kept = new HashSet<string>(StringComparer.Ordinal);
        foreach (ShaderPlace place in places.Where(place => ShaderStacks.NameOf(place.Path).Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            for (string at = place.Path; at.Length > 0 && kept.Add(at); at = ShaderStacks.FolderOf(at))
            {
            }
        }

        return kept;
    }

    /// <summary>The open stack's files under it, their own folders made rows, in role colours, with their problems.</summary>
    private static void AddFiles(List<UiTreeItem> items, string stack, IReadOnlyList<FileLook> files)
    {
        var folders = new HashSet<string>(StringComparer.Ordinal);
        foreach (FileLook file in files.OrderByDescending(file => file.Name.Contains('/')).ThenBy(file => file.Name, StringComparer.Ordinal))
        {
            string[] parts = file.Name.Split('/');
            string above = stack;
            for (int depth = 0; depth < parts.Length - 1; depth++)
            {
                string folder = stack + InStack + string.Join('/', parts.Take(depth + 1)) + "/";
                if (folders.Add(folder))
                    items.Add(new UiTreeItem(folder, above, parts[depth] + "/", Tint: UiRole.TextMuted));
                above = folder;
            }

            string problems = file.Errors > 0 ? $" · {file.Errors}✕" : file.Warnings > 0 ? $" · {file.Warnings}!" : "";
            items.Add(new UiTreeItem(stack + InStack + file.Name, above, parts[^1] + problems, Tint: StackFileLooks.Colour(file.Role)));
        }
    }

    /// <summary>New folders start folded, but those holding the open stack; a filter opens everything it kept.</summary>
    private void Unfold(List<UiTreeItem> items, string open, bool all)
    {
        UiTreeControl.SetExpanded(_tree, id =>
        {
            bool holdsOpen = open == id || open.StartsWith(id + "/", StringComparison.Ordinal) || id.StartsWith(open + InStack, StringComparison.Ordinal);
            if (all || holdsOpen)
                return true;
            return _known.Add(id) ? false : null;
        }, showRows: false);
    }

    /// <summary>Applies right-click menus and picture tooltips in one batch per label to avoid multiple archetype moves.</summary>
    private void GiveMenusAndPictures(IReadOnlyDictionary<string, Entity> looks)
    {
        foreach (Entity node in UiTreeControl.Nodes(_tree))
        {
            string id = node.GetComponent<UiTreeNode>().Id;
            if (id == DepsId)
                continue;
            Entity label = UiTreeControl.Label(node);
            EntityBatch? batch = null;
            EntityBatch Batch() => batch ??= label.Batch();

            if (_menus.Add(label.Id))
            {
                if (FileOf(id) is { } file)
                {
                    if (!file.EndsWith('/'))
                    {
                        Batch().Add(new MenuItems([.. FileMenu, new MenuItem("REMOVE", Confirm: true, $"REMOVE {file} FROM THE STACK?")]));
                        label.OnMenuPicked(item => FileMenuPicked(id, file, item));
                    }
                }
                else
                {
                    string name = ShaderStacks.NameOf(id);
                    Batch().Add(new MenuItems([.. FolderMenu, new MenuItem("DELETE", Confirm: true, $"DELETE {name} AND EVERYTHING IN IT?")]));
                    label.OnMenuPicked(item => MenuPicked(id, item));
                }
            }

            if (_places.TryGetValue(id, out bool stack) && stack && looks.TryGetValue(id, out Entity look))
            {
                Batch().Add(new UiTooltip(id)).Add(new Subject(look)).AddTag<TooltipPicture>();
            }
            else if (label.Tags.Has<TooltipPicture>())
            {
                Batch().RemoveTag<TooltipPicture>().Remove<Subject>().Remove<UiTooltip>();
            }

            batch?.Apply();
        }
    }

    private void MenuPicked(string id, int item)
    {
        string folder = _places.TryGetValue(id, out bool stack) && stack ? ShaderStacks.FolderOf(id) : id;
        switch (item)
        {
            case NewStackItem: _column.Entity.EmitSignal(new MakeStack(folder)); break;
            case NewFolderItem: _column.Entity.EmitSignal(new MakeFolder(folder)); break;
            case RenameItem: BeginRename(id); break;
            case DeleteItem: _column.Entity.EmitSignal(new DeletePlace(id)); break;
        }
    }

    /// <summary>The open stack's file a row stands for (a name ending in / for one of its folders); null for a folder or stack.</summary>
    private static string? FileOf(string id) =>
        id.IndexOf(InStack, StringComparison.Ordinal) is >= 0 and int at ? id[(at + InStack.Length)..] : null;

    private void FileMenuPicked(string id, string file, int item)
    {
        switch (item)
        {
            case NewFileItem: _column.Entity.EmitSignal(new MakeStackFile()); break;
            case RenameFileItem: BeginRename(id); break;
            case RemoveFileItem: _column.Entity.EmitSignal(new RemoveStackFile(file)); break;
        }
    }

    /// <summary>A row's name as the rename field starts on it: a file's whole name in its stack, else the place's last part.</summary>
    private static string NameOf(string id) => FileOf(id) ?? ShaderStacks.NameOf(id);

    /// <summary>Puts the row's name in the field over the tree, with the keys; letting go of them renames it.</summary>
    private void BeginRename(string id)
    {
        _renaming = id;
        _rename.Entity.GetComponent<TextField>().Value = NameOf(id);
        _rename.Hidden(false).Entity.AddTag<TextFieldFocused>();
        _rename.Entity.AddTag<Dirty>();
    }

    /// <summary>Once the rename field lets go of the keys: the name typed goes to the owner, if it is a new one.</summary>
    private void FollowRename()
    {
        if (_renaming is not { } id || _rename.Entity.Tags.Has<TextFieldFocused>())
            return;
        _renaming = null;
        _rename.Hidden();
        string typed = _rename.Entity.GetComponent<TextField>().Value.Trim();
        if (typed.Length == 0 || typed == NameOf(id))
            return;
        if (FileOf(id) is { } file)
            _column.Entity.EmitSignal(new RenameStackFile(file, typed));
        else
            _column.Entity.EmitSignal(new RenamePlace(id, typed));
    }

    public void Dispose()
    {
        _presses.Dispose();
        UiLayout.DeleteSubtree(_column.Entity);
    }
}
