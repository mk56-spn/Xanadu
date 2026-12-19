using System.Collections.Generic;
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

    /// <summary>
    /// The plan names a module's move renames, old to new (<see cref="SpinePlan.Renamed"/>): a new stack's tag and its
    /// <c>_start</c> and <c>_look</c> systems, which <see cref="Rewrite"/> renamed with it. None for a folder.
    /// </summary>
    public IReadOnlyDictionary<string, string> Renames() =>
        Folder || Last(From) == Last(To) ? new Dictionary<string, string>() : SpineNewStack.Renames(Last(From), Last(To));

    /// <summary>A package's name after a folder's move (a package is named for its folder, as a module is); null when it stays.</summary>
    private string? MapPackage(string package) =>
        !Folder ? null
        : package == From ? To
        : package.StartsWith(From + ".", StringComparison.Ordinal) ? To + package[From.Length..]
        : null;

    /// <summary>
    /// A <c>package.xsp</c>'s text after the move: its <c>package</c> name and every name it <c>uses</c> follow a moved
    /// folder (comments and the rest left as they were); a manifest that doesn't parse is left be.
    /// </summary>
    public string RewriteManifest(string text)
    {
        if (!Folder)
            return text;
        List<XSlang.Token> tokens;
        try { tokens = XSlang.Lexer.Read(text, XSlang.PackageManifests.FileName); }
        catch (XSlang.XsError) { return text; }
        var names = new List<(int Start, int End, string Name)>();
        bool named = false;
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Is("package") || tokens[i].Is("uses") || tokens[i].Is(","))
            {
                named = true;
                continue;
            }
            if (!named || !tokens[i].IsWord)
            {
                named = false;
                continue;
            }
            int first = i;
            while (i + 2 < tokens.Count && tokens[i + 1].Is(".") && tokens[i + 2].IsWord)
                i += 2;
            names.Add((tokens[first].Start, tokens[i].End, string.Concat(tokens[first..(i + 1)].Select(token => token.Text))));
            named = false;
        }
        for (int i = names.Count - 1; i >= 0; i--)
            if (MapPackage(names[i].Name) is { } moved)
                text = string.Concat(text.AsSpan(0, names[i].Start), moved, text.AsSpan(names[i].End));
        return text;
    }

    private static string Last(string module) => module[(module.LastIndexOf('.') + 1)..];
}
