using System.Collections.Generic;

namespace Xanadu.Serialisation.Simfiles;

/// <summary>A <c>beat=value</c> pair of a timing tag.</summary>
internal readonly record struct SimChange(double Beat, double Value);

/// <summary>
/// Tempos and stops, with the negative ones turned into warps. Before <c>#WARPS</c>, a chart skipped ahead by making
/// time run backwards (a tempo or a stop below 0) until it had caught up with itself, or by a tempo too fast to take
/// any time. Both are read as StepMania reads them: one warp from where time turned back to the beat where it is past
/// that point again, and a stop for whatever a stop overshoots it by. A file without them comes out as written.
/// </summary>
internal static class SimWarps
{
    /// <summary>Above this, a tempo takes no time at all.</summary>
    private const double Instant = 9_999_999;

    /// <summary>The length of a warp that nothing ends.</summary>
    private const double Forever = 1e9;

    /// <summary>Both lists are ordered by beat, and <paramref name="bpms"/> holds at least one, none of them 0.</summary>
    public static void Add(List<SimChange> bpms, List<SimChange> stops, Action<SimSegmentKind, double, double> add)
    {
        // The tempo at beat 0 is the last one written at or before it, or else the first there is.
        int nextBpm = Math.Max(1, bpms.FindLastIndex(change => change.Beat <= 0) + 1);
        int nextStop = 0;
        double bpm = bpms[nextBpm - 1].Value;
        double at = 0;

        double? warp = Warps(bpm) ? 0 : null;
        // How far time is past the beat the warp started on; below 0, it hasn't caught up.
        double past = 0;
        double before = bpm;
        add(SimSegmentKind.Bpm, 0, Tempo(bpm));

        while (nextBpm < bpms.Count || nextStop < stops.Count)
        {
            bool isBpm = nextStop == stops.Count || (nextBpm < bpms.Count && bpms[nextBpm].Beat <= stops[nextStop].Beat);
            SimChange change = isBpm ? bpms[nextBpm++] : stops[nextStop++];
            if (bpm <= Instant)
                past += (change.Beat - at) * 60 / bpm;
            if (warp is { } start && !Warps(bpm) && past > 0)
                End(start, change.Beat - past * bpm / 60);
            at = change.Beat;

            if (isBpm)
            {
                if (warp is null && Warps(change.Value))
                    (warp, past, before) = (at, 0, bpm);
                bpm = change.Value;
                if (warp is null)
                    add(SimSegmentKind.Bpm, at, bpm);
            }
            else if (warp is { } from)
            {
                past += change.Value;
                if (change.Value > 0 && past > 0)
                {
                    add(SimSegmentKind.Stop, at, past);
                    if (Warps(bpm))
                    {
                        add(SimSegmentKind.Warp, from, at - from);
                        (warp, past) = (at, 0);
                    }
                    else
                    {
                        End(from, at);
                    }
                }
            }
            else if (change.Value < 0)
            {
                (warp, past, before) = (at, change.Value, bpm);
            }
            else if (change.Value > 0)
            {
                add(SimSegmentKind.Stop, at, change.Value);
            }
        }

        if (warp is { } last)
            End(last, Warps(bpm) ? last + Forever : at - past * bpm / 60);

        // The tempo may have changed while time was running back; it holds from the warp's start, where it takes no time.
        void End(double start, double end)
        {
            add(SimSegmentKind.Warp, start, end - start);
            if (bpm != before)
                add(SimSegmentKind.Bpm, start, Tempo(bpm));
            warp = null;
        }
    }

    /// <summary>A tempo as a segment holds it, above 0. One that warps is only ever written inside its warp, where it takes no time.</summary>
    private static double Tempo(double bpm) => Math.Min(Math.Abs(bpm), Instant);

    private static bool Warps(double bpm) => bpm is < 0 or > Instant;
}
