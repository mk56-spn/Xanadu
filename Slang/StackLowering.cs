using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>Every lowering a body goes through before Slang reads it, in the order they run.</summary>
internal static class StackLowering
{
    /// <summary>The body as plain Slang; <paramref name="lists"/> are those it asks the host to fill, and <paramref name="groups"/> the world groups its systems run in. The editor's overlays only present.</summary>
    public static string Lower(string name, string source, bool overlay, out HostList[] lists, out GraphGroup[] groups) =>
        Lower(name, source, overlay, out lists, out groups, out _);

    /// <summary>
    /// The lowering, and the plan the stack's XSlang sections make (<see cref="XsStack.Lower"/>, run last so its offsets
    /// are the final body's); null for a body that runs nothing (a lone shade).
    /// </summary>
    /// <param name="access">What a compile before found each pass reads and writes, for the order; null on the first.</param>
    public static string Lower(string name, string source, bool overlay, out HostList[] lists, out GraphGroup[] groups, out StackBuild? planned,
        XsAccess? access = null)
    {
        lists = [];
        groups = [];
        source = ColourUniforms.Lower(XsFixtures.Lower(source));
        if (overlay)
            return XsStack.Lower(source, out planned, out _, access);
        source = TextLiterals.Lower(name, HostLiterals.Lower(name, FrameRanges.Lower(AutoLaps.Lower(DebugNodes.Lower(source))), out lists));
        source = WatchNodes.Lower(ShapeSites.Lower(ProbeNodes.Lower(DeformGrid.Lower(source))));
        HashSet<string>? screens = lists.Any(list => list.Kind == "Screen")
            ? [.. lists.Where(list => list.Kind == "Screen").Select(list => list.Name)]
            : null;
        return XsStack.Lower(source, out planned, out groups, access, screens);
    }
}
