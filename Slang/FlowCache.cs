using System.Threading;

namespace Xanadu.Slang;

/// <summary>
/// A cache folder (<see cref="SlangShaders.CacheFolder"/>) of one's own: what this thread compiles, and the tasks it
/// starts, is kept there while the rest of the process compiles into the shared one.
/// </summary>
internal static class FlowCache
{
    private sealed record Choice(string? Folder);

    private static readonly AsyncLocal<Choice?> Own = new();

    /// <summary>The folder to compile into: this flow's own, else <paramref name="shared"/>.</summary>
    public static string? Folder(string? shared) => Own.Value is { } own ? own.Folder : shared;

    /// <summary>Compiles into <paramref name="folder"/> from here on, until <see cref="Share"/>.</summary>
    public static void Use(string? folder) => Own.Value = new Choice(folder);

    /// <summary>Back to the process's folder.</summary>
    public static void Share() => Own.Value = null;
}
