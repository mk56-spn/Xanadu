using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The backend's half of the loop guards (<see cref="SpineLoopGuards"/>): each thread may spin <see cref="Budget"/>
/// times through guarded loops; past it every loop it is in ends, and the site it ran out in counts the thread in the
/// <see cref="Outbox"/> (a word a site, never cleared while the plan runs). The IDE reads it back as problems.
/// </summary>
public static class SpineLoopHits
{
    /// <summary>What a loop hit's site carries as its format, so the IDE words it as what went wrong, not as a failed check.</summary>
    public const string Mark = "\u0001loop";

    /// <summary>The outbox counting, a word a site, the threads that ran out of spins there.</summary>
    public const string Outbox = "spineLoopHits";

    /// <summary>
    /// Spins a thread has, over every guarded loop it runs. Big enough for any loop that ends; small enough that a
    /// loop that doesn't, run by every pixel of a frame, ends well before the driver gives up on the GPU.
    /// </summary>
    public const uint Budget = 1u << 17;

    /// <summary><paramref name="ir"/> with the hits outbox when it has guarded loops; else as it is.</summary>
    internal static SpineIr Prepare(SpineIr ir) =>
        ir.LoopSites.Count == 0 || ir.Outboxes.Any(o => o.Name == Outbox)
            ? ir
            : ir with { Outboxes = [.. ir.Outboxes, new SpineOutbox(Outbox, "uint", ir.LoopSites.Count.ToString(), false)] };

    /// <summary>The guard's helper, in the shared header; empty when there are no guarded loops.</summary>
    internal static string Header(SpineIr ir) => ir.LoopSites.Count == 0 ? "" : $$"""
        static uint _spineLoopSpins = 0u;
        bool {{SpineLoopGuards.Check}}(uint site)
        {
            _spineLoopSpins++;
            if (_spineLoopSpins <= {{Budget}}u)
                return true;
            if (_spineLoopSpins == {{Budget}}u + 1u)
                InterlockedAdd(_spineOutbox_{{Outbox}}()[{{SpineSites.Number}}(site)], 1u);
            _spineLoopSpins = {{Budget}}u + 2u;
            return false;
        }

        """;

    /// <summary>The sites the threads ran out in, and how many threads, from the outbox's words.</summary>
    public static List<(SpineSite Site, uint Threads)> Read(IReadOnlyList<SpineSite> sites, System.ReadOnlySpan<uint> words)
    {
        var hits = new List<(SpineSite, uint)>();
        for (int i = 0; i < sites.Count && i < words.Length; i++)
        {
            if (words[i] != 0)
                hits.Add((sites[i], words[i]));
        }
        return hits;
    }
}
