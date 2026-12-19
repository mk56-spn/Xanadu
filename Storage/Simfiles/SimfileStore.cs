using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xanadu.Core.Storage;
using Xanadu.Serialisation.Simfiles;

namespace Xanadu.Storage.Simfiles;

/// <summary>A chart as the song list shows it; its place in <see cref="SimSong.Charts"/> opens it.</summary>
public readonly record struct SimSongChart(SimDifficulty Difficulty, int Meter, string Description);

/// <summary>A song of the list. <paramref name="Key"/> is its folder, <c>pack/song</c>.</summary>
public sealed record SimSong(string Key, string Pack, string Title, string Subtitle, string Artist, IReadOnlyList<SimSongChart> Charts);

/// <summary>One chart ready to play: the song's audio file, the chart's timing and its notes.</summary>
public sealed record SimSongPlay(string AudioFile, SimTiming Timing, IReadOnlyList<SimNote> Notes, IReadOnlyList<string> Problems);

/// <summary>
/// The StepMania songs folder, <c>user://packs</c>, laid out as StepMania's own (<c>pack/song/</c>), so packs copy in as
/// they are. Nothing in it is ever written.
/// </summary>
public sealed class SimfileStore(string root = "user://packs")
{
    private static readonly string[] AudioTypes = [".ogg", ".mp3", ".wav", ".flac"];

    private readonly string _root = Path.GetFullPath(GamePaths.Full(root));

    /// <summary>
    /// Every song with a 4-lane chart and its music there, by pack, then title. The folder is read again each time.
    /// What is left out for being broken is said, by key.
    /// </summary>
    public (IReadOnlyList<SimSong> Songs, IReadOnlyList<string> Problems) List()
    {
        if (!Directory.Exists(_root))
            return ([], []);

        var read = Directory.GetDirectories(_root)
            .SelectMany(Directory.GetDirectories)
            .Order(StringComparer.Ordinal)
            .AsParallel().AsOrdered()
            .Select(Listed)
            .ToArray();
        return (
            [.. read.Select(one => one.Song).OfType<SimSong>()
                .OrderBy(song => song.Pack, StringComparer.OrdinalIgnoreCase)
                .ThenBy(song => song.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(song => song.Key, StringComparer.Ordinal)],
            [.. read.Select(one => one.Problem).OfType<string>()]);
    }

    /// <summary>A listed song's chart, ready to play; null when the song, the chart or the music is gone.</summary>
    public SimSongPlay? Open(string key, int chart)
    {
        string folder = Path.GetFullPath(Path.Combine(_root, key));
        if (!folder.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException($"song '{key}' is outside {root}");
        if (!Directory.Exists(folder) || Read(folder) is not var (file, audio) || audio is null || chart < 0 || chart >= file.Charts.Count)
            return null;

        SimChart chosen = file.Charts[chart];
        (SimNote[] notes, List<string> problems) = SimNotes.Read(chosen.NoteText);
        return new SimSongPlay(audio, chosen.Timing, notes, [.. file.Problems, .. problems]);
    }

    private (SimSong? Song, string? Problem) Listed(string folder)
    {
        string key = Path.GetRelativePath(_root, folder).Replace('\\', '/');
        try
        {
            if (Read(folder) is not var (file, audio) || file.Charts.Count == 0)
                return (null, null);
            if (audio is null)
                return (null, $"{key}: no music file");
            return (new SimSong(
                key,
                key[..key.IndexOf('/')],
                file.Title.Length > 0 ? file.Title : Path.GetFileName(folder),
                file.Subtitle,
                file.Artist,
                [.. file.Charts.Select(chart => new SimSongChart(chart.Difficulty, chart.Meter, chart.Description))]), null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (null, $"{key}: {exception.Message}");
        }
    }

    /// <summary>The folder's simfile (<c>.ssc</c> before <c>.sm</c>, which it supersedes) and its music; null without a simfile.</summary>
    private static (SimFile File, string? Audio)? Read(string folder)
    {
        string[] files = [.. Directory.GetFiles(folder).Order(StringComparer.Ordinal)];
        if ((OfType(".ssc") ?? OfType(".sm")) is not { } path)
            return null;
        SimFile file = SimFile.Read(File.ReadAllBytes(path));
        return (file, Music(files, file.Music));

        string? OfType(string type) => files.FirstOrDefault(name => IsType(name, type));
    }

    /// <summary>
    /// The music a file names, whatever the case of its letters (packs come from Windows), or else the folder's first
    /// audio file. It is picked from the folder's own files, so a pack can't name one outside it.
    /// </summary>
    private static string? Music(string[] files, string name)
    {
        string[] audio = [.. files.Where(file => AudioTypes.Any(type => IsType(file, type)))];
        return audio.FirstOrDefault(file => Path.GetFileName(file).Equals(name, StringComparison.OrdinalIgnoreCase)) ?? audio.FirstOrDefault();
    }

    private static bool IsType(string file, string type) => Path.GetExtension(file).Equals(type, StringComparison.OrdinalIgnoreCase);
}
