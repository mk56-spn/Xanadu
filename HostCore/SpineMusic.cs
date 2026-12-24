using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using Xanadu.Audio;
using Xanadu.Core.Storage;
using Xanadu.Spine;

namespace Xanadu.Host;

/// <summary>
/// A world's music: does the commands of <c>engine.sound</c>, each once and in the order given, and knows where the song is as the player
/// hears it (<see cref="Now"/>, sent with each frame's input) and was when a key was pressed (<see cref="At"/>). While the world is held or
/// run off the clock (<see cref="Hush"/>) the track stands still, its place stepping on with the frames until the world plays again.
/// </summary>
internal sealed class SpineMusic(SoundMixer mixer) : IDisposable
{
    public readonly record struct Command(uint Op, uint Sound, uint KeyLo, uint KeyHi, float Volume, float Seconds, float Fade);

    /// <summary>What the world last said of the music as a whole.</summary>
    public readonly record struct Control(float Speed, uint ChangesPitch, float Volume, float VolumeSeconds);

    private const uint OpPlay = 1, OpPause = 3, OpResume = 4, OpSeek = 5, OpPlaySong = 6;

    /// <summary>The files of the plan's sounds, any of which can be played as music.</summary>
    public IReadOnlyList<string> Files { get; set; } = [];

    /// <summary>Whether the track is held back.</summary>
    public bool Hushed { get; private set; }

    /// <summary>The command that put the music where it is: a sound asked for at a time of the song names it.</summary>
    public uint PlacedBy { get; private set; }

    /// <summary>The track that plays or stands; null without one.</summary>
    public AudioTrack? Track { get; private set; }

    /// <summary>Tracks that die away under the one after them.</summary>
    private readonly List<AudioTrack> _leaving = [];

    /// <summary>Whether the world has the track playing.</summary>
    private bool _playing;

    /// <summary>Where the song is and was. It runs on by itself while the track can't say (no audio), and stands while hushed.</summary>
    private readonly SongClock _song = new();
    private uint _lastCommand;
    private Control _control = new(1f, 0u, 1f, 0f);

    /// <summary>What the last frame recorded was told of the music: while hushed, the truth to go on from.</summary>
    private SpineMusicRow _told;

    /// <summary>A frame is being recorded, told <paramref name="music"/>.</summary>
    public void Recording(SpineMusicRow music)
    {
        _told = music;
        if (!Hushed)
            return;
        _playing = music.Playing != 0;
        _song.Know(Stopwatch.GetTimestamp(), music.Seconds);
    }

    private void GoOnAsTold()
    {
        _playing = _told.Playing != 0;
        Begin(_told.Seconds);
    }

    /// <summary>The song goes on from <paramref name="seconds"/> now, as fast as it plays.</summary>
    private void Begin(double seconds) =>
        _song.Begin(Stopwatch.GetTimestamp(), seconds, _playing && !Hushed ? _control.Speed : 0, _lastCommand);

    /// <summary>
    /// Does what a frame's world had asked for by then and wasn't done yet: <paramref name="commands"/> holds its last ones, each in the
    /// place of its number, and <paramref name="given"/> is how many it ever gave.
    /// </summary>
    public void Hear(ReadOnlySpan<Command> commands, uint given, Control control)
    {
        LetGo();
        uint kept = (uint)commands.Length;
        for (uint n = given - Math.Min(given - Math.Min(given, _lastCommand), kept); n < given; n++)
            Do(commands[(int)(n % kept)], n + 1);
        _lastCommand = given;
        if (control == _control)
            return;
        (Control was, double at) = (_control, Place());
        _control = control;
        if (control.Volume != was.Volume)
            Track?.SlideVolume(Math.Clamp(control.Volume, 0f, 1f), control.VolumeSeconds);
        if ((control.Speed, control.ChangesPitch) == (was.Speed, was.ChangesPitch))
            return;
        Track?.SetSpeed(control.Speed, control.ChangesPitch != 0);
        Begin(at);
    }

    private void Do(Command cmd, uint number)
    {
        double at = Place();
        _lastCommand = number;
        if (cmd.Op is not (OpPause or OpResume))
            PlacedBy = number;
        switch (cmd.Op)
        {
            case OpPlay:
            case OpPlaySong:
                Start(cmd);
                break;
            case OpPause:
                _playing = false;
                Track?.Pause();
                Begin(at);
                break;
            case OpResume:
                _playing = true;
                if (!Hushed)
                    Track?.Resume();
                Begin(at);
                break;
            case OpSeek:
                Track?.DropWaiting();
                Track?.Seek(cmd.Seconds);
                Begin(cmd.Seconds);
                break;
            default:
                End(cmd.Fade);
                Begin(0);
                break;
        }
        // A command a frame from before was told had been done: the track is loaded again, and stands where that frame had it.
        if (Hushed && _told.Seq == number)
            GoOnAsTold();
    }

    /// <summary>The track gives way: at once, or dying away in <paramref name="fade"/> seconds.</summary>
    private void End(float fade)
    {
        _playing = false;
        if (Track is not { } track)
            return;
        Track = null;
        if (fade <= 0 || Hushed || !track.IsPlaying)
        {
            track.Dispose();
            return;
        }
        track.DropWaiting();
        track.FadeOut(fade);
        _leaving.Add(track);
    }

    /// <summary>Lets go of the tracks that have died away.</summary>
    private void LetGo()
    {
        for (int i = _leaving.Count - 1; i >= 0; i--)
        {
            if (!Hushed && _leaving[i].IsPlaying)
                continue;
            _leaving[i].Dispose();
            _leaving.RemoveAt(i);
        }
    }

    private void Start(Command cmd)
    {
        End(cmd.Fade);
        Begin(cmd.Seconds);
        _control = _control with { Volume = cmd.Volume };
        string? file = cmd.Op == OpPlaySong ? SongKeys.File(cmd.KeyLo, cmd.KeyHi) : cmd.Sound < (uint)Files.Count ? Files[(int)cmd.Sound] : null;
        if (file is null)
        {
            Console.WriteLine(cmd.Op == OpPlaySong
                ? $"[SpineMusic] no song in the catalog matches key {cmd.KeyLo:X8}{cmd.KeyHi:X8}: the song clock runs without it"
                : $"[SpineMusic] playMusic: there is no sound {cmd.Sound} among the program's {Files.Count}");
            return;
        }
        _playing = true;
        if (mixer.Bus(SoundMixer.Music) is not { } bus || mixer.Engine!.LoadTrack(GamePaths.Full(file), bus) is not { } track)
        {
            Begin(cmd.Seconds);
            Console.WriteLine($"[SpineMusic] '{file}' can't be played: the song clock runs without it");
            return;
        }
        Track = track;
        track.Volume = cmd.Fade > 0 ? 0f : Math.Clamp(cmd.Volume, 0f, 1f);
        if (cmd.Fade > 0)
            track.SlideVolume(Math.Clamp(cmd.Volume, 0f, 1f), cmd.Fade);
        track.Seek(cmd.Seconds);
        track.SetSpeed(_control.Speed, _control.ChangesPitch != 0);
        if (!Hushed)
            track.Resume();
        Begin(cmd.Seconds);
    }

    /// <summary>Where the music is for the frame about to run, whose input was read at <paramref name="at"/>, <paramref name="dt"/> after the last.</summary>
    public SpineMusicRow Now(long at, float dt)
    {
        if (_playing && Hushed)
            _song.Know(at, SongClock.Move(_song.Now(at), dt, _control.Speed));
        else
            Ask();
        double seconds = _song.Now(at);
        if (_playing && Track is { LengthSeconds: > 0 and var length } && seconds >= length)
        {
            (seconds, _playing) = (length, false);
            Begin(length);
        }
        return new SpineMusicRow((float)seconds, _playing ? 1u : 0u, _lastCommand);
    }

    /// <summary>Where the music was at <paramref name="at"/>, and the last of the world's commands done by then.</summary>
    public (float Seconds, uint Command) At(long at)
    {
        (double seconds, uint command) = _song.At(at);
        return ((float)seconds, command);
    }

    /// <summary>
    /// Asks the track what is being heard: where it is mixed, less what the device still has to play. Not its smoothed place,
    /// which is some milliseconds off for seconds after the device stalls.
    /// </summary>
    private void Ask()
    {
        if (_playing && !Hushed && Track is { IsPlaying: true } track)
            _song.Know(Stopwatch.GetTimestamp(), SongClock.Move(track.Clock.MixedPositionSeconds, -track.Clock.OutputLatencySeconds, _control.Speed));
    }

    /// <summary>The seconds into the track being heard now.</summary>
    private double Place()
    {
        Ask();
        return _song.Now(Stopwatch.GetTimestamp());
    }

    /// <summary>How long from now until the song is at <paramref name="seconds"/>, for a song without a track; null while it stands.</summary>
    public double? Until(double seconds) => _playing && !Hushed ? (seconds - Place()) / _control.Speed : null;

    public void Hush()
    {
        if (Hushed)
            return;
        double at = Place();
        Hushed = true;
        Track?.Pause();
        LetGo();
        Begin(at);
    }

    /// <summary>The world plays again: its track goes on from where its last frame had it.</summary>
    public void Unhush()
    {
        if (!Hushed)
            return;
        double at = Place();
        Hushed = false;
        if (_playing && Track is { } track)
        {
            track.Seek(SongClock.Move(at, track.Clock.OutputLatencySeconds, _control.Speed));
            track.Resume();
        }
        Begin(at);
    }

    /// <summary>An earlier world was put back, whose music was at <paramref name="music"/>.</summary>
    public void Put(SpineMusicRow music)
    {
        (_told, _lastCommand) = (music, music.Seq);
        GoOnAsTold();
    }

    /// <summary>No music, as a new world has it.</summary>
    public void Stop()
    {
        End(0);
        foreach (AudioTrack track in _leaving)
            track.Dispose();
        _leaving.Clear();
        (_lastCommand, PlacedBy) = (0, 0);
        Begin(0);
    }

    public void Dispose() => Stop();
}
