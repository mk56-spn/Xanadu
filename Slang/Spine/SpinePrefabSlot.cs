using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A prefab, or a singleton built as one, and the numbers that are it: its own, which an archetype of what it makes holds in
/// its key, and those of what is built on it, the <paramref name="Span"/> from its own on in all.
/// </summary>
public sealed record SpinePrefabSlot(string Name, int Number, int Span, string? Module = null)
{
    /// <summary>What a key is asked for it by (<see cref="SpineKinds"/>).</summary>
    public uint Mark => SpineKinds.Mark(Number, Span);

    /// <summary>The prefab numbered <paramref name="number"/> and those it is built on, itself first; none for 0.</summary>
    public static IEnumerable<SpinePrefabSlot> Chain(IReadOnlyList<SpinePrefabSlot> prefabs, uint number) =>
        prefabs.Where(p => number >= p.Number && number < p.Number + p.Span).OrderByDescending(p => p.Number);
}
