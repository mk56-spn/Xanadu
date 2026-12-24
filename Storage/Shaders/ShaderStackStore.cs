using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Xanadu.Core.Storage;
using Xanadu.Slang;

namespace Xanadu.Storage.Shaders;

/// <summary>
/// The shader folders under <c>Assets/Shaders</c> in the game folder, for the IDE (<see cref="IShaderStackStore"/>).
/// Under <c>Spine</c> a stack is a module, not a folder: each <c>.xs</c> file, named by its path without the extension
/// (<c>Spine/game/swarm/play</c>), read as itself and every module it <c>use</c>s (Docs/xslang/spine.md §9.3).
/// </summary>
public sealed class ShaderStackStore : IShaderStackStore
{
    public string Root => "Assets/Shaders";

    private const string Library = "Library";
    private const string Module = ".xs";

    private FileSystemWatcher? _watcher;
    private int _changes;

    /// <summary>Watches the folders from the first time it is read; every write, new file, rename or delete moves it.</summary>
    public int Changes
    {
        get
        {
            _watcher ??= Watch();
            return Volatile.Read(ref _changes);
        }
    }

    private FileSystemWatcher Watch()
    {
        var watcher = new FileSystemWatcher(GamePaths.Full(Root))
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size,
        };
        FileSystemEventHandler moved = (_, _) => Interlocked.Increment(ref _changes);
        watcher.Changed += moved;
        watcher.Created += moved;
        watcher.Deleted += moved;
        watcher.Renamed += (_, _) => Interlocked.Increment(ref _changes);
        // Too many at once for the watcher's buffer: some were missed, so say something moved.
        watcher.Error += (_, _) => Interlocked.Increment(ref _changes);
        watcher.EnableRaisingEvents = true;
        return watcher;
    }

    private string SpineRoot => $"{Root}/Spine";

    /// <summary>Whether <paramref name="path"/> is the Spine's folder or under it.</summary>
    private bool InSpine(string path) => path == SpineRoot || path.StartsWith(SpineRoot + "/", StringComparison.Ordinal);

    /// <summary>Whether <paramref name="path"/> names a Spine module: a <c>.xs</c> file there, the extension left off.</summary>
    private bool IsModule(string path) => InSpine(path) && File.Exists(GamePaths.Full(path + Module));

    public IReadOnlyList<ShaderPlace> Places()
    {
        string root = GamePaths.Full(Root);
        if (!Directory.Exists(root))
            return [];
        var places = new List<ShaderPlace>();
        Walk(root, places);
        return places;
    }

    /// <summary>A folder's folders in order, each a stack (not walked into) or a folder of more.</summary>
    private void Walk(string folder, List<ShaderPlace> places)
    {
        foreach (string inner in Directory.EnumerateDirectories(folder).Order(StringComparer.Ordinal))
        {
            string path = Game(inner);
            if (path == $"{Root}/{Library}")
                continue;
            if (InSpine(path))
            {
                places.Add(new ShaderPlace(path, false, false));
                foreach (string file in Directory.EnumerateFiles(inner, "*" + Module).Order(StringComparer.Ordinal))
                    places.Add(new ShaderPlace(Game(file)[..^Module.Length], true, true));
                Walk(inner, places);
                continue;
            }

            bool stack = ShaderStack.IsStack(inner);
            places.Add(new ShaderPlace(path, stack, false));
            if (!stack)
                Walk(inner, places);
        }
    }

    private string Game(string full) => Root + "/" + Path.GetRelativePath(GamePaths.Full(Root), full).Replace('\\', '/');

    public IReadOnlyList<(string Name, string Text)> ManualPages() =>
        [.. Directory.GetFiles(GamePaths.Full("Assets/Manual"), "*.md").Order(StringComparer.Ordinal).Select(file => (Path.GetFileNameWithoutExtension(file), File.ReadAllText(file)))];

    public bool IsStack(string path) => IsModule(path) || (!InSpine(path) && ShaderStack.IsStack(GamePaths.Full(path)));

    public List<StackFile> Read(string stack)
    {
        if (!IsModule(stack))
            return ShaderStack.Read(GamePaths.Full(stack));
        string spine = GamePaths.Full(SpineRoot);
        return
        [
            .. Xanadu.Slang.Spine.SpineModules.Closure(GamePaths.Full(stack + Module), spine)
                .Select(file => new StackFile(Path.GetRelativePath(spine, file).Replace('\\', '/'), File.ReadAllText(file))),
        ];
    }

    /// <summary>A module's files go back where each came from, none deleted: the others in the Spine aren't its own.</summary>
    public string? Write(string stack, IReadOnlyList<StackFile> files, IReadOnlyList<StackFile>? read = null) => Try(() =>
    {
        bool module = IsModule(stack);
        ShaderStack.Write(GamePaths.Full(module ? SpineRoot : stack), files, read, shared: module);
        _history.Keep(stack, files);
    });

    /// <summary>Local history: what each save wrote, in the player's folder.</summary>
    public IReadOnlyList<ShaderPackage> Packages()
    {
        string spine = GamePaths.Full(SpineRoot);
        if (!Directory.Exists(spine))
            return [];
        var packages = new List<ShaderPackage>();
        foreach (string file in Directory.EnumerateFiles(spine, XSlang.PackageManifests.FileName, SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string folder = Game(Path.GetDirectoryName(file)!);
            try
            {
                XSlang.PackageManifest manifest = XSlang.PackageManifests.Parse(File.ReadAllText(file), $"{folder}/{XSlang.PackageManifests.FileName}");
                packages.Add(new ShaderPackage(manifest.Name, folder, manifest.Uses));
            }
            catch (Exception)
            {
                // A manifest that doesn't read is the compiler's to report; the IDE shows the folder as a plain one.
            }
        }
        return packages;
    }

    private static string ProjectFile => GamePaths.Full("user://shader-ide/project");

    public string? Project() => File.Exists(ProjectFile) ? File.ReadAllText(ProjectFile).Trim() is { Length: > 0 } name ? name : null : null;

    public string? KeepProject(string name) => Try(() =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ProjectFile)!);
        File.WriteAllText(ProjectFile, name);
    });

    private static string PageFile => GamePaths.Full("user://shader-ide/page");

    public string? Page() => File.Exists(PageFile) ? File.ReadAllText(PageFile) : null;

    public string? KeepPage(string rows) => Try(() =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PageFile)!);
        File.WriteAllText(PageFile, rows);
    });

    private readonly ShaderHistoryFolder _history = new(GamePaths.Full("user://shader-history"));

    public IReadOnlyList<FileVersion> Versions(string stack, string file) => _history.Versions(stack, file);

    public string? ReadVersion(FileVersion version) => _history.Read(version);

    /// <summary>The journals of unsaved edits, in the player's folder: a folder of them for each checkout of the game.</summary>
    private readonly ShaderJournalFolder _journal = new(GamePaths.Full($"user://shader-journals/{Checkout()}"));

    private static string Checkout()
    {
        string folder = Path.GetFullPath(GamePaths.Full("Assets/Shaders"));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(folder)))[..12];
    }

    public string? Journal(IReadOnlyList<JournalledStack> stacks) => Try(() => _journal.Write(stacks));

    /// <summary>Each stack once, as last edited; older edits of it, from another IDE that ended, go to local history.</summary>
    public IReadOnlyList<JournalledStack> Journalled()
    {
        var held = new List<JournalledStack>();
        Try(() =>
        {
            foreach (JournalledStack stack in _journal.Read())
            {
                if (held.Exists(newer => newer.Stack == stack.Stack))
                    _history.Keep(stack.Stack, stack.Files);
                else
                    held.Add(stack);
            }
        });
        return held;
    }

    public string? MakeFolder(string parent, string name)
    {
        if (!ShaderStacks.IsPlainName(name))
            return $"\"{name}\" isn't a plain name (letters, digits, _ and -)";
        string full = GamePaths.Full($"{parent}/{name}");
        return Directory.Exists(full) ? $"{name} already exists" : Try(() => Directory.CreateDirectory(full));
    }

    public string FreePath(string folder, string stem)
    {
        string name = stem;
        for (int n = 2; Directory.Exists(GamePaths.Full($"{folder}/{name}")) || File.Exists(GamePaths.Full($"{folder}/{name}{Module}")); n++)
            name = $"{stem}_{n}";
        return $"{folder}/{name}";
    }

    public string? MakeStack(string folder, out string path, bool screen = false)
    {
        path = FreePath(folder, screen ? "new_screen" : "new_stack");
        if (!InSpine(folder))
        {
            string canvas = path;
            return Try(() => ShaderStack.Write(GamePaths.Full(canvas), [ShaderStack.NewStack()]));
        }
        string module = ModuleOf(path);
        if (PackageOf(folder) is not { } package || !XSlang.PackageManifests.Owns(package, module))
            return $"a new stack goes in a package's folder, not {folder[(Root.Length + 1)..]}";
        string file = GamePaths.Full(path + Module);
        return Try(() => File.WriteAllText(file, screen ? Xanadu.Slang.Spine.SpineNewStack.Screen(module) : Xanadu.Slang.Spine.SpineNewStack.Text(module)));
    }

    /// <summary>A Spine module's name: its path under the Spine, dotted (<c>learn.new_stack</c>).</summary>
    private string ModuleOf(string path) => path[(SpineRoot.Length + 1)..].Replace('/', '.');

    /// <summary>The package whose folder holds <paramref name="folder"/>: the nearest manifest up from it; null when none.</summary>
    private string? PackageOf(string folder)
    {
        for (string at = folder; InSpine(at) && at != SpineRoot; at = ShaderStacks.FolderOf(at))
        {
            string manifest = GamePaths.Full($"{at}/{XSlang.PackageManifests.FileName}");
            if (!File.Exists(manifest))
                continue;
            try
            {
                return XSlang.PackageManifests.Parse(File.ReadAllText(manifest), manifest).Name;
            }
            catch (Exception)
            {
                return null; // A manifest that doesn't read is the compiler's to report; no package holds the folder.
            }
        }
        return null;
    }

    public string? Move(string from, string to)
    {
        if (IsModule(from))
            return MoveModule(from, to);
        if (!ShaderStacks.IsPlainName(ShaderStacks.NameOf(to)))
            return $"\"{ShaderStacks.NameOf(to)}\" isn't a plain name (letters, digits, _ and -)";
        if (!to.StartsWith(Root + "/", StringComparison.Ordinal) || to.StartsWith(from + "/", StringComparison.Ordinal))
            return $"{to} can't hold {ShaderStacks.NameOf(from)}";
        string target = GamePaths.Full(to);
        if (Directory.Exists(target))
            return $"{to[(Root.Length + 1)..]} already exists";
        return Try(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Directory.Move(GamePaths.Full(from), target);
            if (Xanadu.Slang.Spine.SpineMove.Between(from, to, folder: true) is { } move)
                Follow(move);
        });
    }

    /// <summary>A module's file moved inside the Spine; its name is plain, as its folders' are.</summary>
    private string? MoveModule(string from, string to)
    {
        string name = ShaderStacks.NameOf(to);
        if (!ShaderStacks.IsPlainName(name) || name.Contains('-') || char.IsAsciiDigit(name[0]))
            return $"\"{name}\" can't name a module (a letter or _, then letters, digits and _)";
        if (!InSpine(to) || to == SpineRoot)
            return $"{to} can't hold {ShaderStacks.NameOf(from)}";
        string target = GamePaths.Full(to + Module);
        if (File.Exists(target))
            return $"{to[(Root.Length + 1)..]} already exists";
        return Try(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(GamePaths.Full(from + Module), target);
            if (Xanadu.Slang.Spine.SpineMove.Between(from, to, folder: false) is { } move)
                Follow(move);
        });
    }

    /// <summary>
    /// Every module of the Spine after a move: a module is named for where it is, so the moved ones' <c>module</c>
    /// lines and every <c>use</c> of them name the new place (<see cref="Xanadu.Slang.Spine.SpineMove.Rewrite"/>).
    /// </summary>
    private void Follow(Xanadu.Slang.Spine.SpineMove move)
    {
        foreach (string file in Directory.EnumerateFiles(GamePaths.Full(SpineRoot), "*" + Module, SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            string moved = move.Rewrite(text);
            if (moved != text)
                File.WriteAllText(file, moved);
        }
        if (!move.Folder)
            return;
        foreach (string file in Directory.EnumerateFiles(GamePaths.Full(SpineRoot), XSlang.PackageManifests.FileName, SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            string moved = move.RewriteManifest(text);
            if (moved != text)
                File.WriteAllText(file, moved);
        }
    }

    public string? Delete(string path) => Try(() =>
    {
        if (IsModule(path))
            File.Delete(GamePaths.Full(path + Module));
        else
            Directory.Delete(GamePaths.Full(path), recursive: true);
    });

    private static string? Try(Action change)
    {
        try
        {
            change();
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return exception.Message;
        }
    }
}
