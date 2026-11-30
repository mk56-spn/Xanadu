using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The fixtures a hosted stack runs from in the IDE (<see cref="FixtureNodes"/>, Docs/shader-ide.md "Inputs"): those
/// the last good compile found, the one it ran from, and the one asked for next, which the editor's compile picks up
/// when <see cref="Version"/> moves.
/// </summary>
internal sealed class StackFixtures
{
    /// <summary>The last good compile's fixtures, in the order the stack declares them.</summary>
    public string[] Names { get; private set; } = [];

    /// <summary>The fixture the last good compile runs from; null for none.</summary>
    public string? Running { get; private set; }

    /// <summary>From <c>--fixture=name</c> (<c>none</c> for none): what the first stack opened asks for.</summary>
    public static string? StartAsked { get; set; }

    /// <summary>The fixture asked for: "" for none, else that one, or the stack's first when it has no such one.</summary>
    public string? Asked { get; private set; } = StartAsked;

    /// <summary>Moves each time <see cref="Asked"/> does.</summary>
    public int Version { get; private set; } = StartAsked is null ? 0 : 1;

    /// <summary>What a good compile found and ran from.</summary>
    public void Compiled(string[] names, string? running) => (Names, Running) = (names, running);

    /// <summary>Runs from <paramref name="name"/>: null the stack's first, "" none.</summary>
    public void Use(string? name)
    {
        Asked = name;
        Version++;
    }

    /// <summary>The next fixture, then none, then the first again.</summary>
    public void Next()
    {
        if (Names.Length == 0)
            return;
        int at = Running is null ? -1 : System.Array.IndexOf(Names, Running);
        Use(at + 1 < Names.Length ? Names[at + 1] : "");
    }
}
