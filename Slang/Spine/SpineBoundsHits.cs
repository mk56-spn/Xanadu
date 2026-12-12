using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The backend's half of the bounds checks (<see cref="SpineBounds"/>): an index past its pool or list counts at its
/// site in the <see cref="Outbox"/> with the first bad index, two words a site (never cleared while the plan runs), and
/// is clamped to the last row. The IDE reads it back as problems on the lines.
/// </summary>
public static class SpineBoundsHits
{
    /// <summary>What a bounds hit's site carries as its format, so the IDE words it as an index out of range.</summary>
    public const string Mark = "\u0001bounds";

    /// <summary>The outbox: per site, the reads and writes out of range, then the first bad index.</summary>
    public const string Outbox = "spineBounds";

    /// <summary><paramref name="ir"/> with the outbox when it checks indexes; else as it is.</summary>
    internal static SpineIr Prepare(SpineIr ir) =>
        ir.BoundsSites.Count == 0 || ir.Outboxes.Any(o => o.Name == Outbox)
            ? ir
            : ir with { Outboxes = [.. ir.Outboxes, new SpineOutbox(Outbox, "uint", (ir.BoundsSites.Count * 2).ToString(), false)] };

    /// <summary>The check's helper, in the shared header; empty when nothing is checked.</summary>
    internal static string Header(SpineIr ir) => ir.BoundsSites.Count == 0 ? "" : $$"""
        uint {{SpineBounds.Check}}(uint site, uint i, uint capacity)
        {
            if (i < capacity)
                return i;
            uint was;
            InterlockedAdd(_spineOutbox_{{Outbox}}()[site * 2u], 1u, was);
            if (was == 0u)
                _spineOutbox_{{Outbox}}()[site * 2u + 1u] = i;
            return capacity == 0u ? 0u : capacity - 1u;
        }

        """;

    /// <summary>The sites indexed out of range: how often, and the first bad index.</summary>
    public static List<(SpineSite Site, uint Times, uint Index)> Read(IReadOnlyList<SpineSite> sites, System.ReadOnlySpan<uint> words)
    {
        var hits = new List<(SpineSite, uint, uint)>();
        for (int i = 0; i < sites.Count && 2 * i + 1 < words.Length; i++)
        {
            if (words[2 * i] != 0)
                hits.Add((sites[i], words[2 * i], words[2 * i + 1]));
        }
        return hits;
    }
}
