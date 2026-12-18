using System.Linq;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A Spine module or folder moved or renamed (Docs/engine.md §2 step 7): a module is named for where it is, so its
/// name goes from <see cref="From"/> to <see cref="To"/>, and a folder's every module under it with it. What names it
/// follows (<see cref="Rewrite"/>): its own <c>module</c> line, every <c>use</c> of it, and the tag and systems a new
/// stack was given while they still carry its first name.
/// </summary>
public readonly record struct SpineMove(string From, string To, bool Folder)
{
    /// <summary>The move of the Spine path <paramref name="from"/> to <paramref name="to"/> (game paths, a module's without <c>.xs</c>); null outside the Spine or for no move.</summary>
    public static SpineMove? Between(string from, string to, bool folder) =>
        from != to && Module(from) is { } a && Module(to) is { } b ? new SpineMove(a, b, folder) : null;

    /// <summary>A path's module name: its part under the Spine, dotted; null for the Spine itself or outside it.</summary>
    private static string? Module(string path) =>
        path.StartsWith(ShaderProjects.SpineRoot + "/", StringComparison.Ordinal) ? path[(ShaderProjects.SpineRoot.Length + 1)..].Replace('/', '.') : null;

    /// <summary>A module's name after the move; null when the move leaves it be.</summary>
    public string? Map(string module) =>
        module == From ? Folder ? null : To
        : Folder && module.StartsWith(From + ".", StringComparison.Ordinal) ? To + module[From.Length..]
        : null;

    /// <summary>A Spine file's name (its path under the Spine, <c>learn/a.xs</c>) after the move; null when it stays.</summary>
    public string? MapFile(string name) =>
        name.EndsWith(".xs", StringComparison.Ordinal) && Map(name[..^3].Replace('/', '.')) is { } moved ? moved.Replace('.', '/') + ".xs" : null;

    /// <summary>
    /// A module's text after the move: its <c>module</c> line and its <c>use</c> lines name the new places; a new
    /// stack's tag and systems, still named for the old name, take the new one (in a user of it, the tag).
    /// </summary>
    public string Rewrite(string text)
    {
        var names = SpineModules.ScanNames(text);
        bool own = false, uses = false;
        for (int i = names.Count - 1; i >= 0; i--)
        {
            SpineModules.HeaderName name = names[i];
            if (Map(text.Substring(name.Start, name.Length)) is not { } moved)
                continue;
            (own, uses) = (own || name.Module, uses || !name.Module);
            text = string.Concat(text.AsSpan(0, name.Start), moved, text.AsSpan(name.Start + name.Length));
        }
        return !Folder && (own || uses) ? SpineNewStack.Renamed(text, Last(From), Last(To), own) : text;
    }

    private static string Last(string module) => module[(module.LastIndexOf('.') + 1)..];
}
