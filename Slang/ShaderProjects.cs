using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>A Spine package as the IDE shows it: its name (<c>game.swarm</c>), its folder (a game path) and the packages it uses.</summary>
public sealed record ShaderPackage(string Name, string Folder, IReadOnlyList<string> Uses);

/// <summary>
/// A project, as a C# solution is one (Docs/xslang/spine.md §2.1): a top-level package and the packages under it are its
/// own (<see cref="Packages"/>, the solution's projects), and every package they use, all the way down, is a
/// <see cref="Dependencies"/> (its references). The IDE opens one at a time and shows only what it holds. The canvas
/// project (<see cref="ShaderProjects.Canvas"/>) holds the shader folders outside the Spine, which have no packages.
/// </summary>
public sealed record ShaderProject(string Name, IReadOnlyList<ShaderPackage> Packages, IReadOnlyList<ShaderPackage> Dependencies)
{
    public bool IsCanvas => Name == ShaderProjects.Canvas;

    /// <summary>Whether <paramref name="path"/> (a game path: a folder, a stack or a module) is the project's, its own or a dependency's.</summary>
    public bool Holds(string path, IReadOnlyList<ShaderPackage> all) =>
        IsCanvas ? !ShaderProjects.InSpine(path) : ShaderProjects.PackageOf(path, all) is { } package
            && (Packages.Contains(package) || Dependencies.Contains(package));

    /// <summary>Whether <paramref name="path"/> is in one of the project's own packages.</summary>
    public bool Owns(string path, IReadOnlyList<ShaderPackage> all) =>
        IsCanvas ? !ShaderProjects.InSpine(path) : ShaderProjects.PackageOf(path, all) is { } package && Packages.Contains(package);

    /// <summary>The package whose folder <paramref name="path"/> is, if it is a package's own folder.</summary>
    public ShaderPackage? PackageAt(string path) =>
        Packages.Concat(Dependencies).FirstOrDefault(package => package.Folder == path);
}

/// <summary>The projects the shader folders hold, from their packages (<see cref="IShaderStackStore.Packages"/>).</summary>
public static class ShaderProjects
{
    /// <summary>The canvas project's name: the shader folders outside the Spine.</summary>
    public const string Canvas = "canvas";

    public const string SpineRoot = "Assets/Shaders/Spine";

    public static bool InSpine(string path) => path == SpineRoot || path.StartsWith(SpineRoot + "/", StringComparison.Ordinal);

    /// <summary>Every project: one a top-level package (in name order), then the canvas project.</summary>
    public static IReadOnlyList<ShaderProject> Of(IReadOnlyList<ShaderPackage> packages)
    {
        var byName = packages.ToDictionary(package => package.Name, StringComparer.Ordinal);
        var projects = new List<ShaderProject>();
        foreach (ShaderPackage top in packages.Where(package => !package.Name.Contains('.')).OrderBy(package => package.Name, StringComparer.Ordinal))
        {
            List<ShaderPackage> own = [.. packages.Where(package => package.Name == top.Name || package.Name.StartsWith(top.Name + ".", StringComparison.Ordinal))
                .OrderBy(package => package.Name, StringComparer.Ordinal)];
            var used = new SortedSet<string>(StringComparer.Ordinal);
            var waiting = new Stack<string>(own.SelectMany(package => package.Uses));
            while (waiting.TryPop(out string? name))
            {
                if (own.Exists(package => package.Name == name) || !used.Add(name) || !byName.TryGetValue(name, out ShaderPackage? found))
                    continue;
                foreach (string next in found.Uses)
                    waiting.Push(next);
            }
            projects.Add(new ShaderProject(top.Name, own, [.. used.Where(byName.ContainsKey).Select(name => byName[name])]));
        }
        projects.Add(new ShaderProject(Canvas, [], []));
        return projects;
    }

    /// <summary>The package <paramref name="path"/> is in: the one whose folder is the longest prefix of it; null outside every package.</summary>
    public static ShaderPackage? PackageOf(string path, IReadOnlyList<ShaderPackage> packages) =>
        packages.Where(package => path == package.Folder || path.StartsWith(package.Folder + "/", StringComparison.Ordinal))
            .MaxBy(package => package.Folder.Length);

    /// <summary>The project a stack or file at <paramref name="path"/> belongs to: the one owning its package, or the canvas one.</summary>
    public static ShaderProject? Owning(IReadOnlyList<ShaderProject> projects, string path, IReadOnlyList<ShaderPackage> packages) =>
        projects.FirstOrDefault(project => project.Owns(path, packages));
}
