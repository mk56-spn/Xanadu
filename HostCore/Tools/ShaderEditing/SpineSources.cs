using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xanadu.Core.Storage;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The Spine modules a stack can <c>use</c>, every <c>.xs</c> under <c>Assets/Shaders/Spine</c>, read as the editor
/// reads the Slang library: for going to where a name is declared (Docs/xslang/spine.md §12.6), opened read-only.
/// </summary>
internal static class SpineSources
{
    public static string Root => GamePaths.Full("Assets/Shaders/Spine");

    /// <summary>Every module's path and text.</summary>
    public static IReadOnlyList<(string Path, string Text)> All() =>
        Directory.Exists(Root)
            ? [.. Directory.EnumerateFiles(Root, "*.xs", SearchOption.AllDirectories).Order().Select(path => (path, File.ReadAllText(path)))]
            : [];

    /// <summary>One module's text; null when it is gone.</summary>
    public static string? Read(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

    /// <summary>Whether <paramref name="path"/> is one of them.</summary>
    public static bool Holds(string path) =>
        path.EndsWith(".xs", System.StringComparison.Ordinal) && Path.GetFullPath(path).StartsWith(Path.GetFullPath(Root), System.StringComparison.Ordinal);

    /// <summary>The label the editor shows a module under: from the shader folder down (<c>Spine/engine/input.xs</c>).</summary>
    public static string Label(string path) => Path.GetRelativePath(Path.GetDirectoryName(Root)!, path).Replace('\\', '/');
}
