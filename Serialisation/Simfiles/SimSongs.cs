using System.Collections.Generic;

namespace Xanadu.Serialisation.Simfiles;

/// <summary>A chart as the song list shows it; its place in <see cref="SimSong.Charts"/> opens it.</summary>
public readonly record struct SimSongChart(SimDifficulty Difficulty, int Meter, string Description);

/// <summary>A song of the list. <paramref name="Key"/> is its folder, <c>pack/song</c>.</summary>
public sealed record SimSong(string Key, string Pack, string Title, string Subtitle, string Artist, IReadOnlyList<SimSongChart> Charts);

/// <summary>One chart ready to play: the song's audio file, the chart's timing and its notes.</summary>
public sealed record SimSongPlay(string AudioFile, SimTiming Timing, IReadOnlyList<SimNote> Notes, IReadOnlyList<string> Problems);

/// <summary>The StepMania songs the player has, which Storage reads.</summary>
public interface ISimSongs
{
    /// <summary>Every song with a 4-lane chart and its music there, and what is left out for being broken, by key.</summary>
    (IReadOnlyList<SimSong> Songs, IReadOnlyList<string> Problems) List();

    /// <summary>A listed song's chart, ready to play; null when the song, the chart or the music is gone.</summary>
    SimSongPlay? Open(string key, int chart);
}

/// <summary>Where a world's songs come from: set by Storage with the game's files.</summary>
public static class SimSongs
{
    public static ISimSongs? Store { get; private set; }

    public static void Use(ISimSongs? store) => Store = store;
}
