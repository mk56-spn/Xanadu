using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The shader library as the editor reads it from disk (the Spine modules too, for where their names are declared):
/// completions, where its names are declared and its shapes'
/// handle tags. The first two are read off the frame, as nothing asks for them until the code is worked on and
/// reading them takes a while; the tags are read at once, for the preview's handles.
/// </summary>
internal sealed class EditorLibrary
{
    /// <summary>Parsed snapshot of the shipped library: shared across editor opens and pre-warmed off the main thread.</summary>
    internal sealed record LibrarySnapshot(
        string Folder,
        IReadOnlyList<(string Path, string Text)> Modules,
        string[] Sources,
        SlangHints Hints,
        SlangColours Colours,
        SlangHandleTags Tags);

    private static readonly object SnapshotLock = new();
    private static string? _snapshotFolder;
    private static Task<LibrarySnapshot>? _snapshotTask;

    /// <summary>Starts parsing the shader library on a background thread so opening the first editor doesn't stall frame 2.</summary>
    public static void Warm() => GetSnapshotTask(SlangShaders.LibraryPath ?? "");

    /// <summary>Invalidates the cached library snapshot after a library module is edited and saved.</summary>
    public static void Forget()
    {
        lock (SnapshotLock)
        {
            _snapshotFolder = null;
            _snapshotTask = null;
        }
    }

    public static LibrarySnapshot SnapshotFor(string folder) => GetSnapshotTask(folder).GetAwaiter().GetResult();

    private static Task<LibrarySnapshot> GetSnapshotTask(string folder)
    {
        string key = Path.TrimEndingDirectorySeparator(folder);
        lock (SnapshotLock)
        {
            if (_snapshotTask is not null && string.Equals(_snapshotFolder, key, StringComparison.Ordinal))
                return _snapshotTask;
            _snapshotFolder = key;
            return _snapshotTask = Task.Run(() => BuildSnapshot(key));
        }
    }

    private static LibrarySnapshot BuildSnapshot(string root)
    {
        IReadOnlyList<(string Path, string Text)> modules = SlangShaders.LibraryModules();
        // Completions read the modules in the library's folders (xanadu/, rhythm/), as imported; the umbrella modules only re-export them.
        string[] sources = [.. modules.Where(m => Path.GetDirectoryName(m.Path) != root).Select(m => m.Text)];
        var hints = new SlangHints();
        foreach ((_, string text) in modules)
            hints.Read(text);
        SlangColours colours = SlangColours.FromLibrary(root);
        SlangHandleTags tags = SlangHandleTags.FromSources(sources);
        return new LibrarySnapshot(root, modules, sources, hints, colours, tags);
    }

    private readonly Task<(SlangCompletions Completions, SlangLibraryDeclarations Declarations)> _read;

    /// <param name="view">The preview, whose prelude and provided values the completions offer too.</param>
    public EditorLibrary(IEditorPreview view, LibrarySnapshot? snapshot = null)
    {
        LibrarySnapshot snap = snapshot ?? SnapshotFor(SlangShaders.LibraryPath ?? "");
        Tags = snap.Tags;
        string prelude = view.Prelude;
        var provided = view.Provided.ToArray();
        _read = Task.Run(() => (
            SlangCompletions.FromSources(prelude.Length > 0 ? snap.Sources.Append(prelude) : snap.Sources, ShaderConstants.Library, provided),
            SlangLibraryDeclarations.FromModules(snap.Modules, SpineSources.All())));
    }

    public SlangHandleTags Tags { get; }

    /// <summary>The completions, waiting for them if they are still being read.</summary>
    public SlangCompletions Completions => _read.Result.Completions;

    /// <summary>The completions once read, else null: for what asks every frame and can do without for now.</summary>
    public SlangCompletions? Ready => _read.IsCompletedSuccessfully ? _read.Result.Completions : null;

    public SlangLibraryDeclarations Declarations => _read.Result.Declarations;

    /// <summary>Where the library declares the name at (or just before) the caret; null when it doesn't.</summary>
    public LibraryPlace? Find(Xanadu.Ui.Editing.TextBuffer buffer)
    {
        string line = buffer.Lines[buffer.Line];
        return Declarations.Find(line, buffer.Column) ?? (buffer.Column > 0 ? Declarations.Find(line, buffer.Column - 1) : null);
    }
}
