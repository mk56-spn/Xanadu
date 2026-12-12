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
    private readonly Task<(SlangCompletions Completions, SlangLibraryDeclarations Declarations)> _read;

    /// <param name="view">The preview, whose prelude and provided values the completions offer too.</param>
    public EditorLibrary(IEditorPreview view)
    {
        IReadOnlyList<(string Path, string Text)> modules = SlangShaders.LibraryModules();
        string root = Path.TrimEndingDirectorySeparator(SlangShaders.LibraryPath ?? "");
        // Completions read the modules in the library's folders (xanadu/, rhythm/), as imported; the umbrella modules only re-export them.
        string[] sources = [.. modules.Where(m => Path.GetDirectoryName(m.Path) != root).Select(m => m.Text)];
        Tags = SlangHandleTags.FromSources(sources);
        string prelude = view.Prelude;
        var provided = view.Provided.ToArray();
        _read = Task.Run(() => (
            SlangCompletions.FromSources(prelude.Length > 0 ? sources.Append(prelude) : sources, ShaderConstants.Library, provided),
            SlangLibraryDeclarations.FromModules(modules, SpineSources.All())));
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
