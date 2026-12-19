using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What the IDE's explorer (<c>Assets/Shaders/Spine/ide/explorer.xs</c>, a tree on the GPU) shows, as rows for its
/// inbox: every folder and stack of the shader folders, the open stack opened out to its files (and their folders);
/// with a project open (<see cref="ShaderProject"/>, like a solution), only it: its own packages at the top, each
/// package's folder named for its package, then DEPENDENCIES, the packages it uses. Unsaved stacks carry a mark, up
/// through their folders. The rows above the open stack are sent to open, the open file (or stack) to be selected; the
/// folds, the filter and the selection are then the GPU's. What the world asks of a row comes back with its key
/// (<see cref="Request"/>): each is a signal on the entity given (<see cref="OpenStack"/>, <see cref="OpenStackFile"/>,
/// <see cref="MakeStack"/>, <see cref="MakeFolder"/>, <see cref="RenamePlace"/>, <see cref="DeletePlace"/>,
/// <see cref="MakeStackFile"/>, <see cref="RenameStackFile"/>, <see cref="RemoveStackFile"/>) for its owner, who changes
/// the disk and shows it again.
/// </summary>
internal sealed class ExplorerRows
{
    /// <summary>Between a stack's path and one of its files' names in a row's id.</summary>
    private const string InStack = "//";

    private const string Unsaved = " *";

    /// <summary>The row the open project's dependencies hang under.</summary>
    private const string DepsId = "deps:";

    /// <summary>A row before it is placed: its id, its parent's, its words, its colour (a paint; null the text's), its menu.</summary>
    private readonly record struct Item(string Id, string? Above, string Label, Color? Tint, uint Menu, bool Picks);

    /// <summary>Every row id sent this run, by key: asks in flight still find theirs after the list moves on.</summary>
    private readonly Dictionary<uint, string> _ids = [];

    /// <summary>The places last shown, by path: true for a stack.</summary>
    private Dictionary<string, bool> _places = [];

    /// <summary>The open stack's files, by name.</summary>
    private HashSet<string> _tabs = [];

    /// <summary>The Spine folder the open file stack's tabs are named from (<c>Assets/Shaders/Spine/</c>); null for a stack folder.</summary>
    private string? _tabRoot;

    private string _open = "";

    /// <summary>What the rows were last made from: the places and files lists are replaced when they change, never edited.</summary>
    private (object? Places, string Open, object? Files, string? OpenFile, string? Project, int Theme) _shown;
    private readonly HashSet<string> _unsavedShown = new(StringComparer.Ordinal);

    /// <summary>A row just made, to start editing its name once it shows (<see cref="NameNew"/>), and until when it is waited for.</summary>
    private (NameNew Row, long Until)? _fresh;

    /// <summary>How long a row just made is waited for: the disk and the editor's files reach the rows a frame or two later.</summary>
    private const long FreshMs = 2000;

    /// <summary>The row <paramref name="row"/> names starts editing its name when it shows, selected.</summary>
    public void Name(NameNew row) => _fresh = (row, Environment.TickCount64 + FreshMs);

    /// <summary>The rows, in the tree's order (each after the row above it).</summary>
    public IdeFileRow[] Rows { get; private set; } = [];

    /// <summary>
    /// The rows for these places, the open stack opened out to its files and the open file picked; made again only when
    /// what they show changes (then true). <paramref name="unsaved"/> holds the stacks with edits not yet saved.
    /// </summary>
    public bool Show(IReadOnlyList<ShaderPlace> places, string open, IReadOnlyList<FileLook> files, string? openFile, IReadOnlySet<string> unsaved,
        ShaderProject? project = null, IReadOnlyList<ShaderPackage>? packages = null)
    {
        if (project is not null && packages is not null)
            places = Scoped(places, project, packages);
        (object?, string, object?, string?, string?, int) shown = (_scopedFrom ?? places, open, files, openFile, project?.Name, UiThemes.Version);
        if (_fresh is { Until: var until } && Environment.TickCount64 > until)
            _fresh = null;
        if (shown == _shown && _unsavedShown.SetEquals(unsaved) && _fresh is null)
            return false;
        _shown = shown;
        _unsavedShown.Clear();
        _unsavedShown.UnionWith(unsaved);
        _places = places.ToDictionary(place => place.Path, place => place.Stack);

        var items = new List<Item>();
        foreach (ShaderPlace place in places)
        {
            string folder = ShaderStacks.FolderOf(place.Path);
            bool dirty = unsaved.Any(stack => stack == place.Path || stack.StartsWith(place.Path + "/", StringComparison.Ordinal));
            string label = ShaderStacks.NameOf(place.Path) + (place.File ? XsStack.Extension : place.Stack ? "" : "/") + (dirty ? Unsaved : "");
            if (project?.PackageAt(place.Path) is { } package)
            {
                bool own = project.Packages.Contains(package);
                string? above = _places.ContainsKey(folder) ? folder : own ? null : DepsId;
                if (!own && above == DepsId && !items.Exists(item => item.Id == DepsId))
                    items.Add(new Item(DepsId, null, "DEPENDENCIES", UiRole.TextMuted, 0, false));
                items.Add(new Item(place.Path, above, $"[{package.Name}]" + (dirty ? Unsaved : ""), own ? null : UiRole.TextDim, IdeFileRow.MenuPlace, place.Stack || place.File));
                continue;
            }
            items.Add(new Item(place.Path, _places.ContainsKey(folder) ? folder : null, label, place.Stack ? null : UiRole.TextMuted,
                IdeFileRow.MenuPlace, place.Stack || place.File));
        }

        // A stack folder opens out to its files; a file is itself, the files it uses its tabs.
        if (places.Any(place => place.Path == open && !place.File))
            AddFiles(items, open, files);
        _tabs = [.. files.Select(file => file.Name)];
        _tabRoot = places.Any(place => place.Path == open && place.File) && files.FirstOrDefault(file =>
            open.EndsWith("/" + file.Name[..^XsStack.Extension.Length], StringComparison.Ordinal)) is { Name: { } entry }
            ? open[..^(entry.Length - XsStack.Extension.Length)]
            : null;
        string picked = _tabRoot is { } tabRoot && openFile is not null ? tabRoot + openFile[..^XsStack.Extension.Length]
            : openFile is null ? open : open + InStack + openFile;
        _open = open;
        Rows = Placed(items, picked);
        return true;
    }

    /// <summary>The items in the tree's order (each under the one above it, in the order they came), the rows above the picked one revealed.</summary>
    private IdeFileRow[] Placed(List<Item> items, string picked)
    {
        var below = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var known = new HashSet<string>(items.Select(item => item.Id), StringComparer.Ordinal);
        var tops = new List<int>();
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Above is { } above && known.Contains(above))
            {
                if (!below.TryGetValue(above, out List<int>? under))
                    below[above] = under = [];
                under.Add(i);
            }
            else
                tops.Add(i);
        }

        UiThemeRoles theme = UiThemes.All[UiThemes.IndexOf(UiThemes.Tools)];
        var rows = new List<IdeFileRow>(items.Count);
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new Stack<(int Item, uint Parent)>();
        for (int i = tops.Count - 1; i >= 0; i--)
            stack.Push((tops[i], IdeFileRow.None));
        while (stack.TryPop(out var next))
        {
            Item item = items[next.Item];
            uint key = KeyOf(item.Id);
            _ids[key] = item.Id;
            bool branch = below.TryGetValue(item.Id, out List<int>? under);
            at[item.Id] = rows.Count;
            rows.Add(new IdeFileRow
            {
                Name = IdeFileRow.Name48.Of(item.Label),
                Parent = next.Parent,
                Key = key,
                Flags = (branch ? IdeFileRow.Branch : 0) | (item.Picks ? IdeFileRow.Pickable : 0) | item.Menu,
                Colour = item.Tint is { } tint ? Packed(UiPaint.Resolve(tint, theme)) : 0,
            });
            for (int i = (under?.Count ?? 0) - 1; i >= 0; i--)
                stack.Push((under![i], (uint)rows.Count - 1));
        }

        IdeFileRow[] placed = [.. rows];
        if (at.TryGetValue(picked, out int current) || at.TryGetValue(_open, out current))
            Reveal(placed, current, IdeFileRow.Current);
        if (_fresh is { Row: var fresh } && FreshIds(fresh).FirstOrDefault(at.ContainsKey) is { } named)
        {
            Reveal(placed, at[named], IdeFileRow.Rename);
            _fresh = null;
        }
        return placed;
    }

    /// <summary>Marks a row with <paramref name="flag"/> and opens every row above it.</summary>
    private static void Reveal(IdeFileRow[] rows, int row, uint flag)
    {
        rows[row].Flags |= flag;
        for (uint p = rows[row].Parent; p != IdeFileRow.None; p = rows[p].Parent)
            rows[p].Flags |= IdeFileRow.Reveal;
    }

    /// <summary>The ids a row just made may have: its place, or its file under its stack (or as a Spine file's place).</summary>
    private IEnumerable<string> FreshIds(NameNew row)
    {
        if (row.File is not { } file)
        {
            yield return row.Path;
            yield break;
        }
        yield return row.Path + InStack + file;
        if (_tabRoot is { } root && file.EndsWith(XsStack.Extension, StringComparison.Ordinal))
            yield return root + file[..^XsStack.Extension.Length];
    }

    private static uint Packed(Color c) =>
        (uint)(Math.Clamp(c.R, 0f, 1f) * 255f + 0.5f) | (uint)(Math.Clamp(c.G, 0f, 1f) * 255f + 0.5f) << 8
        | (uint)(Math.Clamp(c.B, 0f, 1f) * 255f + 0.5f) << 16 | Math.Max((uint)(Math.Clamp(c.A, 0f, 1f) * 255f + 0.5f), 1u) << 24;

    /// <summary>A row's key: its id hashed (FNV-1a), never 0.</summary>
    private static uint KeyOf(string id)
    {
        uint hash = 2166136261;
        foreach (char c in id)
            hash = (hash ^ c) * 16777619;
        return hash == 0 ? 1 : hash;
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

    /// <summary>The open stack's files under it, their own folders made rows, in role colours, with their problems.</summary>
    private static void AddFiles(List<Item> items, string stack, IReadOnlyList<FileLook> files)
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
                    items.Add(new Item(folder, above, parts[depth] + "/", UiRole.TextMuted, 0, false));
                above = folder;
            }

            string problems = file.Errors > 0 ? $"  {file.Errors} err" : file.Warnings > 0 ? $"  {file.Warnings} warn" : "";
            items.Add(new Item(stack + InStack + file.Name, above, parts[^1] + problems, StackFileLooks.Colour(file.Role), IdeFileRow.MenuFile, true));
        }
    }

    /// <summary>
    /// Carries out an explorer ask of the world's (<see cref="IdeRequest.Explore"/> … <see cref="IdeRequest.RemoveFile"/>) for the row
    /// with its key, as signals on <paramref name="on"/>; <paramref name="named"/> is the name typed for a rename.
    /// </summary>
    public void Request(IdeRequest request, Entity on, string? named)
    {
        string id = _ids.GetValueOrDefault(request.Key, "");
        switch (request.Verb)
        {
            case IdeRequest.Explore: Explore(id, on); break;
            case IdeRequest.NewStack: on.EmitSignal(new MakeStack(Folder(id))); break;
            case IdeRequest.NewFolder: on.EmitSignal(new MakeFolder(Folder(id))); break;
            case IdeRequest.NewFile: on.EmitSignal(new MakeStackFile()); break;
            case IdeRequest.DeletePlace when id.Length > 0 && id != DepsId && FileOf(id) is null: on.EmitSignal(new DeletePlace(id)); break;
            case IdeRequest.RemoveFile when FileOf(id) is { } file && !file.EndsWith('/'): on.EmitSignal(new RemoveStackFile(file)); break;
            case IdeRequest.Rename when named is { } typed: Rename(id, typed.Trim(), on); break;
        }
    }

    private void Explore(string id, Entity on)
    {
        if (FileOf(id) is { } name)
        {
            if (!name.EndsWith('/'))
                on.EmitSignal(new OpenStackFile(name));
        }
        else if (TabOf(id) is { } tab)
            on.EmitSignal(new OpenStackFile(tab));
        else if (_places.TryGetValue(id, out bool stack) && stack && id != _open)
            on.EmitSignal(new OpenStack(id));
    }

    private void Rename(string id, string typed, Entity on)
    {
        // The row's words start the edit: what they add to the name (the unsaved mark, the problems, a folder's slash,
        // a file place's extension, a package's brackets) comes off again.
        typed = System.Text.RegularExpressions.Regex.Replace(typed, @"(\s+\*)?(\s+\d+ (err|warn))?$", "").Trim();
        if (typed.StartsWith('[') && typed.EndsWith(']'))
            typed = typed[1..^1];
        typed = typed.TrimEnd('/');
        if (typed.EndsWith(XsStack.Extension, StringComparison.Ordinal) && !NameOf(id).EndsWith(XsStack.Extension, StringComparison.Ordinal))
            typed = typed[..^XsStack.Extension.Length];
        if (id.Length == 0 || id == DepsId || typed.Length == 0 || typed == NameOf(id))
            return;
        if (FileOf(id) is { } file)
        {
            if (!file.EndsWith('/'))
                on.EmitSignal(new RenameStackFile(file, typed));
        }
        else
            on.EmitSignal(new RenamePlace(id, typed));
    }

    /// <summary>The folder a new thing goes in, for the row picked: a folder itself, a stack's folder, else the top.</summary>
    private string Folder(string id) =>
        id.Length == 0 || id == DepsId ? ShaderStacks.Store.Root
        : id.IndexOf(InStack, StringComparison.Ordinal) is >= 0 and int at ? ShaderStacks.FolderOf(id[..at])
        : _places.TryGetValue(id, out bool stack) && stack ? ShaderStacks.FolderOf(id) : id;

    /// <summary>A file place's tab in the open stack (a file it uses, or itself); null when it isn't one.</summary>
    private string? TabOf(string id) =>
        _tabRoot is { } root && id.StartsWith(root, StringComparison.Ordinal) && _tabs.Contains(id[root.Length..] + XsStack.Extension)
            ? id[root.Length..] + XsStack.Extension
            : null;

    /// <summary>The open stack's file a row stands for (a name ending in / for one of its folders); null for a folder or stack.</summary>
    private static string? FileOf(string id) =>
        id.IndexOf(InStack, StringComparison.Ordinal) is >= 0 and int at ? id[(at + InStack.Length)..] : null;

    /// <summary>A row's name as a rename starts on it: a file's whole name in its stack, else the place's last part.</summary>
    private static string NameOf(string id) => FileOf(id) ?? ShaderStacks.NameOf(id);
}
