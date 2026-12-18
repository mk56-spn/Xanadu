using System;
using System.Collections.Generic;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>One cap of a Spine world: a short name, what it is, how much of it is used, and how much there is.</summary>
public readonly record struct SpineGauge(string Name, string Meaning, long Used, long Cap)
{
    /// <summary>How full, 0 to 1 (more when past it).</summary>
    public float Share => Cap <= 0 ? 0f : (float)Used / Cap;
}

/// <summary>
/// How full a Spine world's caps are, read back a few frames late with its error words (Docs/xslang/spine.md §10.6
/// makes a full cap loud; this shows it coming). Ids and the pool are high-water marks (a freed id or block is
/// reused before the mark moves); commands and added values are the most one playback has taken since the plan loaded.
/// </summary>
public sealed record SpineWorldGauges(long Live, IReadOnlyList<SpineGauge> Caps)
{
    // Words of the world meta's header (SpineAbi's SpineWorldMeta), after the error words.
    private const int SequenceId = SpineWorldLayout.ErrorWords, ArchCount = SequenceId + 2, PoolCursor = SequenceId + 10,
        LiveCount = SequenceId + 12, CommandPeak = SequenceId + 14, ValuePeak = SequenceId + 15;

    internal static SpineWorldGauges Read(SpineWorldLayout w, ReadOnlySpan<uint> header) => new(header[LiveCount],
    [
        new("ids", "entity ids handed out (a freed one is used again first)", Math.Min(header[SequenceId], (uint)w.Ids), w.Ids),
        new("archetypes", "archetypes made", Math.Min(header[ArchCount], (uint)w.Archetypes), w.Archetypes),
        new("pool", "heap pool bytes taken (a freed block is used again first)", header[PoolCursor],
            header[SpineWorldLayout.PoolBytesWord] != 0 ? header[SpineWorldLayout.PoolBytesWord] : w.PoolBytes),
        new("commands", "the most structural commands one playback took", header[CommandPeak], w.Commands),
        new("values", "the most added-value bytes one playback took", header[ValuePeak], w.ValueBytes),
    ]);
}
