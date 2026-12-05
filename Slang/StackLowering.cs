namespace Xanadu.Slang;

/// <summary>Every lowering a body goes through before Slang reads it, in the order they run.</summary>
internal static class StackLowering
{
    /// <summary>The body as plain Slang; <paramref name="lists"/> are those it asks the host to fill, and <paramref name="groups"/> the world groups its systems run in. The editor's overlays only present.</summary>
    public static string Lower(string name, string source, bool overlay, out HostList[] lists, out GraphGroup[] groups) =>
        Lower(name, source, overlay, out lists, out groups, out _);

    /// <summary>
    /// The lowering, and the plan an XSlang stack's sections make (<see cref="XsStack.Lower"/>, run last so its offsets
    /// are the final body's); null for a Slang stack, whose plan is read from the text (<see cref="StackBuild.Of"/>).
    /// </summary>
    public static string Lower(string name, string source, bool overlay, out HostList[] lists, out GraphGroup[] groups, out StackBuild? planned)
    {
        lists = [];
        groups = [];
        planned = null;
        source = ColourUniforms.Lower(XsFixtures.Lower(FixtureNodes.Lower(source)));
        if (overlay)
            return XsStack.Lower(PresentDraws.Lower(source), out planned, out _);
        source = TextLiterals.Lower(name, HostLiterals.Lower(name, FrameRanges.Lower(DebugNodes.Lower(source)), out lists));
        source = WatchNodes.Lower(ShapeSites.Lower(ProbeNodes.Lower(PresentDraws.Lower(BuildMeshEach.Lower(name, BuildEach.Lower(name, BuildSystems.Lower(name, BuildWorld.Lower(name, DeformGrid.Lower(source), out groups))))))));
        source = XsStack.Lower(source, out planned, out GraphGroup[] made);
        if (made.Length > 0)
            groups = made;
        return source;
    }
}
