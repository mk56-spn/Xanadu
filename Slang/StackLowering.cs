namespace Xanadu.Slang;

/// <summary>Every lowering a body goes through before Slang reads it, in the order they run.</summary>
internal static class StackLowering
{
    /// <summary>The body as plain Slang; <paramref name="lists"/> are those it asks the host to fill, and <paramref name="groups"/> the world groups its systems run in. The editor's overlays only present.</summary>
    public static string Lower(string name, string source, bool overlay, out HostList[] lists, out GraphGroup[] groups)
    {
        lists = [];
        groups = [];
        source = ColourUniforms.Lower(FixtureNodes.Lower(source));
        if (overlay)
            return PresentDraws.Lower(source);
        source = TextLiterals.Lower(name, HostLiterals.Lower(name, FrameRanges.Lower(DebugNodes.Lower(source)), out lists));
        return WatchNodes.Lower(ShapeSites.Lower(ProbeNodes.Lower(PresentDraws.Lower(BuildMeshEach.Lower(name, BuildEach.Lower(name, BuildSystems.Lower(name, BuildWorld.Lower(name, DeformGrid.Lower(source), out groups))))))));
    }
}
