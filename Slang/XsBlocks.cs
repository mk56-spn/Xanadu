using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary><c>block T name[a, b] [cached | shared];</c>: a library's block laid where the stack declares it.</summary>
internal static class XsBlocks
{
    /// <summary>The declaration kept as blank room, where the plan's rewrite declares the block's struct.</summary>
    public static string Room(XsFile file, BlockItem block) => new([.. block.At.Of(file.Text).Select(c => c == '\n' ? '\n' : ' ')]);

    /// <summary>The block's lists and owned images, added to <paramref name="buffers"/>/<paramref name="images"/>, and the bundle that hands them to its struct.</summary>
    public static BuildBundle Lay(BlockItem block, string label, int start, int end, BuildConstants constants, List<BuildBuffer> buffers, List<BuildImage> images)
    {
        int open = block.Type.IndexOf('<');
        string name = open < 0 ? block.Type : block.Type[..open].Trim();
        string? holds = open < 0 ? null : block.Type[(open + 1)..block.Type.LastIndexOf('>')].Trim();
        BlockType type = StackLibrary.Block(name) ?? throw new XsError(label, block.Line, $"{name} isn't a block a library ships");
        if ((holds is null) != (type.Generic is null))
            throw new XsError(label, block.Line, type.Generic is null
                ? $"a {name} holds what it always does: block {name} {block.Name}…;"
                : $"say what {block.Name} holds: block {name}<T> {block.Name}…;");
        if (block.Sizes.Count != type.Sizes.Length)
            throw new XsError(label, block.Line, type.Sizes.Length == 0
                ? $"a {name} has no sizes: block {block.Type} {block.Name};"
                : $"a {name} is sized by {string.Join(", ", type.Sizes)}: block {block.Type} {block.Name}[{string.Join(", ", type.Sizes)}];");
        if ((block.Cached || block.Shared) && !type.Cacheable)
            throw new XsError(label, block.Line, $"a {name} changes every frame (it keeps a history), so it is never {(block.Cached ? "[Cached]" : "[Shared]")}");
        long[] sizes = [.. block.Sizes.Select(size => BuildPasses.Evaluate(BuildPasses.ParseAt(size, start), start, constants.Of) is { Whole: true, Long: >= 1 } value
            ? value.Long
            : throw new XsError(label, block.Line, $"a block's size is a whole number the compiler knows, at least 1; not {size}"))];
        try
        {
            return BuildBlocks.Lay(type, block.Name, holds, sizes, block.Cached, start, end, buffers, shared: block.Shared, images: images);
        }
        catch (BuildProblem problem)
        {
            throw new XsError(label, block.Line, problem.Message.TrimEnd('.'));
        }
    }
}
