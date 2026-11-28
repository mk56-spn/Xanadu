using System.Linq;

namespace Xanadu.Slang;

/// <summary>What a schedule's call is checked against: the arguments a pass takes, the blocks it takes, and the words for each.</summary>
internal static class BuildCallChecks
{
    /// <summary>Throws unless <paramref name="block"/> is what <paramref name="parameter"/> takes.</summary>
    public static void Block(BuildBundle block, BuildParameter parameter, string called, int index)
    {
        string wanted = parameter.Holds is { } holds ? $"{parameter.Block}<{holds}>" : parameter.Block!;
        if (block.Block.Name != parameter.Block || parameter.Holds is not null && block.Type != wanted)
            throw new BuildProblem(index, $"{called} takes a {wanted} for {parameter.Name}; {block.Name} is a {block.Type}.");
    }

    /// <summary>The problem with <c>block.name(…)</c> when no library pass takes such a block first: the ones its module gives it.</summary>
    public static string NoPass(BuildBundle block, string name) =>
        $"{block.Name} is a {block.Block.Name}, which has no pass {name}" + (block.Block.Library.Passes
            .Where(pass => pass.Parameters.FirstOrDefault(parameter => parameter.Block is not null)?.Block == block.Block.Name)
            .Select(pass => pass.Name).ToList() is { Count: > 0 } passes ? $": {block.Block.Library.Name} gives it {string.Join(", ", passes)}." : ".");

    /// <summary>A type's own name, without the module or namespace before it: <c>bvh.Node</c> is <c>Node</c>.</summary>
    public static string Element(string type) => type[(type.LastIndexOfAny(['.', ':']) + 1)..];

    public static string Takes(string called, BuildParameter[] parameters) =>
        $"{called} takes {parameters.Length} argument{(parameters.Length == 1 ? "" : "s")} ({string.Join(", ", parameters.Select(parameter => parameter.Name))}).";
}
