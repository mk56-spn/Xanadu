namespace Xanadu.Slang;

/// <summary>Every lowering a body goes through before Slang reads it, in the order they run.</summary>
internal static class StackLowering
{
    /// <summary>The body as plain Slang; <paramref name="words"/> are its <c>[Words]</c> lists. The editor's overlays only present.</summary>
    public static string Lower(string name, string source, bool overlay, out WordList[] words)
    {
        words = [];
        if (overlay)
            return PresentDraws.Lower(source);
        source = TextLiterals.Lower(name, WordLiterals.Lower(name, source, out words));
        return ProbeNodes.Lower(PresentDraws.Lower(BuildMeshEach.Lower(name, BuildEach.Lower(name, BuildSystems.Lower(name, source)))));
    }
}
