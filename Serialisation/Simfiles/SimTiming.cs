using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Xanadu.Serialisation.Simfiles;

/// <summary>
/// What a timing segment does, in the order segments on one row apply: a delay holds the song before the row's notes,
/// a stop after them.
/// </summary>
public enum SimSegmentKind
{
    /// <summary>Value: beats per minute from here on, always above 0.</summary>
    Bpm,

    /// <summary>Value: seconds.</summary>
    Delay,

    /// <summary>Value: seconds.</summary>
    Stop,

    /// <summary>Value: how many rows pass in no time. Notes in them can't be hit.</summary>
    Warp,
}

/// <summary>One timing segment, starting at <paramref name="Row"/> (48ths of a beat).</summary>
public readonly record struct SimSegment(int Row, SimSegmentKind Kind, float Value);

/// <summary>
/// How a chart's rows fall on its music: beat 0 is heard <paramref name="Offset"/> seconds <b>before</b> the music
/// starts (StepMania's sign, so usually negative). <paramref name="Segments"/> are ordered by row, then kind, with one of a
/// kind per row, and the first is always a <see cref="SimSegmentKind.Bpm"/> at row 0.
/// </summary>
public sealed record SimTiming(float Offset, IReadOnlyList<SimSegment> Segments)
{
    private const int RowsPerBeat = 48;

    /// <summary>StepMania's last row; a warp that never ends goes to it.</summary>
    private const int LastRow = 1 << 30;

    private static readonly string[] Tags = ["OFFSET", "BPMS", "STOPS", "FREEZES", "DELAYS", "WARPS"];

    /// <summary>The beat heard <paramref name="seconds"/> into the music. It stands still through a stop or a delay, and jumps over a warp.</summary>
    public float BeatAt(float seconds)
    {
        double at = -Offset, beats = 0, tempo = 60;
        foreach ((int row, SimSegmentKind kind, float value) in Segments)
        {
            double beat = (double)row / RowsPerBeat, reached = at + Math.Max(0, beat - beats) * 60 / tempo;
            if (beat > 0 && reached > seconds)
                break;
            (at, beats) = (reached, Math.Max(beats, beat));
            if (kind == SimSegmentKind.Bpm)
                tempo = value;
            else if (kind == SimSegmentKind.Warp)
                beats += value / RowsPerBeat;
            else if (at + value > seconds)
                return (float)beats;
            else
                at += value;
        }
        return (float)(beats + (seconds - at) * tempo / 60);
    }

    /// <summary>Whether a chart writes timing of its own, which then replaces the song's.</summary>
    internal static bool IsIn(IReadOnlyDictionary<string, string> chart) => Tags.Any(tag => SimFile.Text(chart, tag).Length > 0);

    /// <summary>The timing <paramref name="tags"/> write. A chart's takes only a missing offset or tempo from its <paramref name="song"/>.</summary>
    internal static SimTiming Read(
        IReadOnlyDictionary<string, string> tags, List<string> problems, IReadOnlyDictionary<string, string>? song = null)
    {
        string Own(string tag) => SimFile.Text(tags, tag) is { Length: > 0 } text || song is null ? SimFile.Text(tags, tag) : SimFile.Text(song, tag);

        double offset = 0;
        if (Own("OFFSET") is { Length: > 0 } written && !Number(written, out offset))
            problems.Add($"#OFFSET: {written} isn't a number");

        List<SimChange> bpms = Changes("BPMS", Own("BPMS"), problems);
        if (bpms.RemoveAll(change => change.Value == 0) > 0)
            problems.Add("#BPMS: a tempo of 0 is left out");
        if (bpms.Count == 0)
        {
            problems.Add("#BPMS: no tempo, so 60");
            bpms.Add(new SimChange(0, 60));
        }

        List<SimChange> stops = Changes("STOPS", SimFile.Text(tags, "STOPS"), problems);
        stops.AddRange(Changes("FREEZES", SimFile.Text(tags, "FREEZES"), problems));
        stops = [.. stops.OrderBy(stop => stop.Beat)];

        var segments = new SortedDictionary<(int Row, SimSegmentKind Kind), float>();
        // A row holds one segment of a kind: the last written wins.
        void Add(SimSegmentKind kind, double beat, double value) => segments[(Row(beat), kind)] =
            kind == SimSegmentKind.Warp ? Row(value) : (float)value;

        SimWarps.Add(bpms, stops, Add);
        foreach (SimChange delay in Positive("DELAYS"))
            Add(SimSegmentKind.Delay, delay.Beat, delay.Value);
        foreach (SimChange warp in Positive("WARPS"))
            Add(SimSegmentKind.Warp, warp.Beat, warp.Value);
        return new SimTiming((float)offset, [.. segments.Select(segment => new SimSegment(segment.Key.Row, segment.Key.Kind, segment.Value))]);

        IEnumerable<SimChange> Positive(string tag)
        {
            List<SimChange> changes = Changes(tag, SimFile.Text(tags, tag), problems);
            if (changes.RemoveAll(change => change.Value < 0) > 0)
                problems.Add($"#{tag}: one below 0 is left out");
            return changes.Where(change => change.Value > 0);
        }
    }

    /// <summary>The nearest row to a beat, a half going to the even one, as StepMania rounds.</summary>
    private static int Row(double beat) => (int)Math.Min(Math.Round(beat * RowsPerBeat, MidpointRounding.ToEven), LastRow);

    /// <summary>A tag's <c>beat=value</c> pairs, by beat; on one beat, in the order written.</summary>
    private static List<SimChange> Changes(string tag, string text, List<string> problems)
    {
        var changes = new List<SimChange>();
        foreach (string pair in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string[] sides = pair.Split('=');
            if (sides.Length < 2 || !Number(sides[0], out double beat) || !Number(sides[1], out double value))
                problems.Add($"#{tag}: {pair} isn't beat=value");
            else if (beat < 0 && tag != "BPMS")
                problems.Add($"#{tag}: {pair} is before beat 0");
            else
                changes.Add(new SimChange(beat, value));
        }

        return [.. changes.OrderBy(change => change.Beat)];
    }

    private static bool Number(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
