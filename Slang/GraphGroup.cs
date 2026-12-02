using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>A world group a graph runs systems in (<see cref="BuildWorld"/>): its name and its systems' passes, in run order.</summary>
public sealed record GraphGroup(string Name, string[] Passes)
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
