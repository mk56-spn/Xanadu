using System.Collections.Generic;
using System.Globalization;

namespace Xanadu.Serialisation.Simfiles;

public enum SimDifficulty
{
    Beginner,
    Easy,
    Medium,
    Hard,
    Challenge,
    Edit,
}

/// <summary>
/// One 4-lane chart. <paramref name="NoteText"/> is its notes as the file writes them: listing songs never needs them
/// read, so <see cref="SimNotes.Read"/> does that for the one chart that is played.
/// </summary>
public sealed record SimChart(SimDifficulty Difficulty, int Meter, string Description, SimTiming Timing, string NoteText);

/// <summary>
/// A StepMania song, from <c>.sm</c> or <c>.ssc</c> (Docs/xslang/frame-lists.md §3). Only its <c>dance-single</c>
/// charts are kept. <paramref name="Music"/> is the audio file's name as written. <paramref name="Problems"/> says
/// what couldn't be read; everything else still was.
/// </summary>
public sealed record SimFile(
    string Title, string Subtitle, string Artist, string Music, IReadOnlyList<SimChart> Charts, IReadOnlyList<string> Problems)
{
    private const string Style = "dance-single";

    public static SimFile Read(byte[] bytes)
    {
        var problems = new List<string>();
        var song = new Dictionary<string, string>();
        var charts = new List<Dictionary<string, string>>();
        // .ssc opens each chart with #NOTEDATA and the tags after it are the chart's; .sm puts a whole chart in #NOTES.
        Dictionary<string, string>? open = null;
        foreach (MsdTag tag in MsdText.Read(bytes))
        {
            if (tag.Name == "NOTEDATA")
                charts.Add(open = []);
            else if (open is not null || tag.Name != "NOTES")
                (open ?? song)[tag.Name] = tag.Values[0].Trim();
            else if (tag.Values.Length >= 6)
                charts.Add(Packed(tag.Values));
            else
                problems.Add($"a #NOTES has {tag.Values.Length} parts, not 6");
        }

        SimTiming timing = SimTiming.Read(song, problems);
        var read = new List<SimChart>();
        foreach (var chart in charts)
        {
            if (!Text(chart, "STEPSTYPE").Equals(Style, StringComparison.OrdinalIgnoreCase))
                continue;
            string description = Text(chart, "DESCRIPTION");
            read.Add(new SimChart(
                Difficulty(Text(chart, "DIFFICULTY"), description),
                int.TryParse(Text(chart, "METER"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int meter) ? meter : 1,
                description,
                SimTiming.IsIn(chart) ? SimTiming.Read(chart, problems, song) : timing,
                chart.TryGetValue("NOTES", out string? notes) ? notes : Text(chart, "NOTES2")));
        }

        return new SimFile(Text(song, "TITLE"), Text(song, "SUBTITLE"), Text(song, "ARTIST"), Text(song, "MUSIC"), read, problems);
    }

    internal static string Text(IReadOnlyDictionary<string, string> tags, string name) => tags.GetValueOrDefault(name, "");

    /// <summary>An <c>.sm</c> chart's parts, under the names <c>.ssc</c> gives them.</summary>
    private static Dictionary<string, string> Packed(string[] parts) => new()
    {
        ["STEPSTYPE"] = parts[0].Trim(),
        ["DESCRIPTION"] = parts[1].Trim(),
        ["DIFFICULTY"] = parts[2].Trim(),
        ["METER"] = parts[3].Trim(),
        ["NOTES"] = parts[5].Trim(),
    };

    /// <summary>The difficulty by today's name or an older game's. Before Challenge had a name, files said so in the description.</summary>
    private static SimDifficulty Difficulty(string name, string description) => name.ToLowerInvariant() switch
    {
        "beginner" => SimDifficulty.Beginner,
        "easy" or "basic" or "light" => SimDifficulty.Easy,
        "medium" or "another" or "trick" or "standard" or "difficult" => SimDifficulty.Medium,
        "hard" or "ssr" or "maniac" or "heavy" => description.ToLowerInvariant() is "smaniac" or "challenge"
            ? SimDifficulty.Challenge
            : SimDifficulty.Hard,
        "challenge" or "smaniac" or "expert" or "oni" => SimDifficulty.Challenge,
        _ => SimDifficulty.Edit,
    };
}
