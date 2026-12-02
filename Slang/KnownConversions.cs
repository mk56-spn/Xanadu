using System;
using System.Collections.Generic;
using System.Threading;

namespace Xanadu.Slang;

/// <summary>
/// The float3s the last compile of each body took as colours (<see cref="SlangColourConversions"/>): kept so the next
/// compile of the same body skips the failing pass (the editor makes many), and for the editor's hints.
/// </summary>
internal static class KnownConversions
{
    private static readonly Lock Guard = new();
    private static readonly Dictionary<string, ColourConversion[]> Known = new(StringComparer.Ordinal);

    /// <summary>What the last compile of exactly <paramref name="source"/> converted; empty when it hasn't been compiled.</summary>
    public static IReadOnlyList<ColourConversion> Of(string source)
    {
        lock (Guard)
            return Known.TryGetValue(source, out ColourConversion[]? known) ? known : [];
    }

    public static void Remember(string source, List<ColourConversion> conversions)
    {
        lock (Guard)
        {
            if (Known.Count > 64)
                Known.Clear();
            Known[source] = [.. conversions];
        }
    }

    /// <summary>Everything gone: the library changed, so any body may convert differently.</summary>
    public static void Forget()
    {
        lock (Guard)
            Known.Clear();
    }
}
