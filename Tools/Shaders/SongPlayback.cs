using System.Collections.Generic;
using System.Linq;
using Xanadu.Audio;
using Xanadu.Core.Storage;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Model.Levels;
using Xanadu.Storage.Levels;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// A stand-in for music in the tool until it plays songs properly: <c>--song[=name]</c> plays one of the game's songs
/// on a loop, and the previews run on its clock (<see cref="PreviewSystem.Music"/>): <c>time</c> is the song's seconds,
/// <c>beat</c> its beats from its own timing.
/// </summary>
internal sealed class SongPlayback : IDisposable
{
    private const float Volume = 0.8f;

    /// <summary>The song asked for on the command line: part of its id, slug or title; empty for the first; null for none.</summary>
    public static string? Pick { get; set; }

    private readonly ITrackAudio _audio = new MiniaudioTrackAudio(pathResolver: GamePaths.Full);
    private readonly LoadedSong _song;
    private readonly TempoMap _tempo;

    private SongPlayback(LoadedSong song)
    {
        (_song, _tempo) = (song, song.Tempo());
        _audio.Play(song.AudioFile, Volume);
        PreviewSystem.Music = Clock;
    }

    /// <summary>Plays the song <paramref name="pick"/> names; null, said on the console, when no playable song matches.</summary>
    public static SongPlayback? Start(string pick)
    {
        // The game's catalog, as the game reads it.
        IReadOnlyList<LoadedSong> songs = new SongStore(catalogPath: GamePaths.Full(SongStore.CatalogFile)).Playable();
        LoadedSong? song = pick.Length == 0 ? songs.FirstOrDefault() : songs.FirstOrDefault(s => Matches(s, pick));
        if (song is null)
        {
            Console.WriteLine($"--song: no playable song matches '{pick}'; there are: {string.Join(", ", songs.Select(s => s.Slug))}");
            return null;
        }

        Console.WriteLine($"--song: playing {song.Title} by {song.Artist} ({TempoText.Bpm(song.Bpm)} BPM)");
        return new SongPlayback(song);
    }

    private static bool Matches(LoadedSong song, string pick) =>
        new[] { song.Id, song.Slug, song.Title }.Any(name => name.Contains(pick, StringComparison.OrdinalIgnoreCase));

    /// <summary>The song's seconds and beats now, starting it again when it has run out.</summary>
    private (float Seconds, float Beats) Clock()
    {
        if (!_audio.IsPlaying)
            _audio.Play(_song.AudioFile, Volume);
        float seconds = _audio.PositionSeconds;
        return (seconds, (float)_tempo.BeatAt(seconds * 1000.0));
    }

    public void Dispose()
    {
        PreviewSystem.Music = null;
        _audio.Dispose();
    }
}
