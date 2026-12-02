using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>
/// A world group a graph runs systems in (<see cref="BuildWorld"/>): its name and its systems' passes, in run order.
/// <paramref name="Own"/>: the stack's own group, not one of the library's, which every stack shares.
/// <paramref name="Gap"/>: the place of the library group it runs after (-1 before the first), which is how the host
/// merges every stack's groups into one frame (<see cref="WorldGroups"/>).
/// </summary>
public sealed record GraphGroup(string Name, string[] Passes, bool Own = false, int Gap = 0)
{
    /// <summary>The group whose system <paramref name="pass"/> is, or -1 for none.</summary>
    public static int Of(string pass, IReadOnlyList<GraphGroup> groups)
    {
        for (int g = 0; g < groups.Count; g++)
            if (groups[g].Passes.Contains(pass))
                return g;
        return -1;
    }
}
