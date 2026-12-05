using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>A mesh shape (an <c>IMeshShape</c>, the stack's own or the library's) as a mesh draw makes it: how big it is.</summary>
internal static partial class MeshShapes
{
    /// <summary>The corners and triangles of shape <paramref name="type"/>: the stack's own, else the library's.</summary>
    public static (long, long) Sizes(string type, string source, BuildConstants constants, int at)
    {
        Match written = ShapeType().Match(type);
        string shape = written.Groups["shape"].Value;
        foreach ((string code, BuildConstants? own) in new[] { (BuildText.Blank(source), (BuildConstants?)null) }
                     .Concat(StackLibrary.Named(written.Groups["space"].Success ? written.Groups["space"].Value : "mesh") is { } library
                         ? [(library.Code, (BuildConstants?)new BuildConstants(library.Code))] : []))
        {
            Match declared = Regex.Match(code, $@"\bstruct\s+{shape}\s*(?:<\s*let\s+(?<param>\w+)\s*:\s*\w+\s*>)?\s*:[^{{]*\bIMeshShape\b[^{{]*\{{");
            if (!declared.Success)
                continue;
            int open = declared.Index + declared.Length - 1;
            string body = code[open..BuildText.Matching(code, open)];
            BuildValue? n = written.Groups["n"].Success ? BuildPasses.Evaluate(BuildPasses.ParseAt(written.Groups["n"].Value, at), at, constants.Of) : null;
            if (declared.Groups["param"].Success != n is not null)
                throw new BuildProblem(at, n is null ? $"{shape} says how many: {shape}<n>." : $"{shape} takes no count: drop the <…>.");
            BuildValue? Lookup(string word) => word == declared.Groups["param"].Value ? n : own?.Of(word) ?? constants.Of(word);
            long Size(string part) =>
                Regex.Match(body, $@"\b{part}\s*=\s*(?<e>[^;]+);") is { Success: true } size
                && BuildPasses.Evaluate(BuildPasses.ParseAt(size.Groups["e"].Value, at), at, Lookup) is { Whole: true } value
                    ? value.Long
                    : throw new BuildProblem(at, $"{shape} says how many corners and triangles it has: static const uint CORNERS = …; and TRIANGLES.");
            return (Size("CORNERS"), Size("TRIANGLES"));
        }

        throw new BuildProblem(at, $"{type} isn't a mesh shape: hand back MeshPart, or a shape such as mesh.Star<5> (an IMeshShape).");
    }

    [GeneratedRegex(@"^(?:(?<space>\w+)\.)?(?<shape>\w+)(?:\s*<\s*(?<n>[^<>]+?)\s*>)?$")]
    private static partial Regex ShapeType();
}
