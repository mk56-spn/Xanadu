using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// A draw's own depth: the <c>[Depth]</c> image it names in its access (grammar.md §4). One that draws without a blend
/// says <c>out</c> it (tests and keeps what it covers); a blended one says <c>in</c> it (tests, keeps nothing), so the
/// order from data puts the writers before the readers. A draw naming none tests against the runner's pooled depth.
/// </summary>
internal static class XsDepth
{
    /// <summary>The image index of <paramref name="system"/>'s depth, or -1 for the pooled one.</summary>
    /// <param name="targets">The images it merges into (empty: the frame).</param>
    public static int Of(SystemItem system, BuildPass pass, int[] targets, IReadOnlyList<BuildImage> images, string label)
    {
        int Depth(string name) => images.ToList().FindIndex(image => image.Name == name.Replace('.', '_') && image.Depth);
        int[] written = [.. system.Writes.Select(Depth).Where(image => image >= 0)];
        int[] read = [.. system.Reads.Select(Depth).Where(image => image >= 0)];
        if (written.Length + read.Length == 0)
            return -1;
        if (written.Length + read.Length > 1)
            throw new XsError(label, system.Line, $"{system.Name} draws against one [Depth] image, not {string.Join(" and ", written.Concat(read).Select(image => images[image].Name))}");
        int depth = written.Length > 0 ? written[0] : read[0];
        string name = images[depth].Name;
        if (targets.Length == 0)
            throw new XsError(label, system.Line, $"{system.Name} merges into frame, which has its own depth; a [Depth] image goes with draws into images of the stack");
        if (pass.Translucent && written.Length > 0)
            throw new XsError(label, system.Line, $"{system.Name} blends, so it tests {name} and keeps nothing in it: say in {name}");
        if (!pass.Translucent && read.Length > 0)
            throw new XsError(label, system.Line, $"{system.Name} draws without a blend, so it keeps what it covers in {name}: say out {name}");
        if (images[depth].Size != images[targets[0]].Size)
            throw new XsError(label, system.Line, $"{system.Name} draws into {images[targets[0]].Name} and {name}, which have different sizes; all targets of one draw must share one size");
        return depth;
    }
}
