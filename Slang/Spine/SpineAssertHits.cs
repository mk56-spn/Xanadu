using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The backend's half of GPU asserts (<see cref="SpineAsserts"/>): an assert that fails counts its thread in the
/// <see cref="Outbox"/> and keeps the first entity it failed for, two words a site (never cleared while the plan runs).
/// An entity system tells it which entity its thread runs for; elsewhere there is none. The IDE reads it back: a count
/// that rose pauses the run and opens the line.
/// </summary>
public static class SpineAssertHits
{
    /// <summary>What an assert's site carries as its format, so the IDE words it as an assert that failed.</summary>
    public const string Mark = "\u0001assert";

    /// <summary>The outbox: per site, the threads it failed in, then the first entity's id + 1 (0 for none).</summary>
    public const string Outbox = "spineAsserts";

    /// <summary><paramref name="ir"/> with the outbox when it has asserts; else as it is.</summary>
    internal static SpineIr Prepare(SpineIr ir) =>
        ir.AssertSites.Count == 0 || ir.Outboxes.Any(o => o.Name == Outbox)
            ? ir
            : ir with { Outboxes = [.. ir.Outboxes, new SpineOutbox(Outbox, "uint", (ir.AssertSites.Count * 2).ToString(), false)] };

    /// <summary>The line an entity system's thread says its entity with, when its body asserts.</summary>
    internal static string Enter(string body) =>
        body.Contains(SpineAsserts.Check + "(", StringComparison.Ordinal) ? "    _spineAssertEntity = _eid + 1u;" : "";

    /// <summary>The assert's helper, in the shared header; empty when there are no asserts.</summary>
    internal static string Header(SpineIr ir) => ir.AssertSites.Count == 0 ? "" : $$"""
        static uint _spineAssertEntity = 0u;
        void {{SpineAsserts.Check}}(uint site, bool ok)
        {
            if (ok)
                return;
            site = {{SpineSites.Number}}(site);
            uint was;
            InterlockedAdd(_spineOutbox_{{Outbox}}()[site * 2u], 1u, was);
            if (was == 0u)
                _spineOutbox_{{Outbox}}()[site * 2u + 1u] = _spineAssertEntity;
        }

        """;

    /// <summary>The asserts that failed: their site, how many threads, and the first entity's id (null for none).</summary>
    public static List<(SpineSite Site, uint Threads, uint? Entity)> Read(IReadOnlyList<SpineSite> sites, System.ReadOnlySpan<uint> words)
    {
        var hits = new List<(SpineSite, uint, uint?)>();
        for (int i = 0; i < sites.Count && 2 * i + 1 < words.Length; i++)
        {
            if (words[2 * i] != 0)
                hits.Add((sites[i], words[2 * i], words[2 * i + 1] == 0 ? null : words[2 * i + 1] - 1));
        }
        return hits;
    }
}
