using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using Xanadu.Audio;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Spine;

namespace Xanadu.Host;

/// <summary>
/// Plays what a world's <c>engine.sound</c> asks for: the cues its systems wrote, read back with the outboxes. Each cue
/// carries the frame it was asked in, and the frames are stamped as they are recorded, so every few seconds it prints
/// how long cues took from their frame being recorded to being heard here, and whether a readback was missed. A world's
/// first <see cref="WarmupFrames"/> frames aren't timed.
/// <para>
/// The music goes the same way, and back: <see cref="Now"/> is where the track is as the player hears it, sent with each
/// frame's input, so a world's song clock is the audio's own; and <see cref="At"/> is where it was when a key was pressed. A world held or run off the clock is <see cref="Hush"/>ed: its
/// cues aren't played and its track stands still, its place stepping on with the frames until the world plays again.
/// </para>
/// </summary>
internal sealed class SpineSounds : IDisposable
{
    /// <summary>The files of the plan's sounds, as the bank was made from them.</summary>
    private IReadOnlyList<string> _files = [];

    private readonly record struct Cue(uint Sound, uint Frame, float Volume, float Pitch, float Pan);
    private readonly record struct MusicCommand(uint Op, uint Sound, uint KeyLo, uint KeyHi, float Volume, float Seconds);
    private readonly record struct MusicSpeed(float Speed, uint ChangesPitch);

    private static readonly OutboxId<Cue> Cues = new("soundCues");
    private static readonly OutboxId<uint> Count = new("soundCount");
    private static readonly OutboxId<MusicCommand> Music = new("musicCmd");
    private static readonly OutboxId<uint> MusicSeq = new("musicSeq");
    private static readonly OutboxId<MusicSpeed> Speed = new("musicSpeed");
    private const int Stamps = 256;
    private const double ReportSeconds = 3;

    private const uint MusicPlay = 1;
    private const uint MusicStop = 2;
    private const uint MusicPause = 3;
    private const uint MusicResume = 4;
    private const uint MusicSeek = 5;
    private const uint MusicPlaySong = 6;

    /// <summary>
    /// Frames a world runs before its cues are timed: its start (compiling, loading, the first uploads) stalls frames,
    /// and would make the timing about that rather than about the readback. Their cues still play.
    /// </summary>
    private const uint WarmupFrames = 120;

    /// <summary>The number of the first sound a world's files brought (<c>engine.sound</c>'s <c>LoadedSounds</c>); those the program names are below it.</summary>
    private const uint FirstLoaded = 0x10000;

    private SoundBank _bank = new([], pathResolver: GamePaths.Full);
    private SoundBank? _loaded;
    private MiniaudioTrackAudio? _music;
    private uint _lastMusicSeq;

    /// <summary>Whether the world has the track playing.</summary>
    private bool _playing;

    /// <summary>Where the song is and was. It runs on by itself while the track can't say (no audio), and stands while hushed.</summary>
    private readonly SongClock _song = new();
    private bool _hushed;
    private MusicSpeed _speed = new(1f, 0u);

    /// <summary>What the last frame recorded was told of the music: while hushed, the truth to go on from.</summary>
    private SpineMusicRow _musicState;
    private readonly long[] _stamped = new long[Stamps];
    private long _lastFrame = -1, _lastReport = Stopwatch.GetTimestamp();
    private int _cues, _missed;
    private double _sum, _least = double.MaxValue, _most;
    private long _framesSum;

    /// <summary>
    /// The sounds a plan declares (<c>sound Name = "file";</c>, numbered in program order): the bank is made again when
    /// they differ from the last plan's, and keeps its decoded sounds when they don't.
    /// </summary>
    public void Use(IReadOnlyList<string> files)
    {
        if (files.SequenceEqual(_files))
            return;
        StopMusic();
        _bank.Dispose();
        (_files, _bank) = (files, new SoundBank([.. files], pathResolver: GamePaths.Full));
    }

    /// <summary>The sounds of the files the world opened last, in place of those before.</summary>
    public void Load(SoundBank sounds)
    {
        _loaded?.Dispose();
        _loaded = sounds;
    }

    /// <summary>Frame <paramref name="frame"/> is being recorded now, told <paramref name="music"/>: what its cues are timed from.</summary>
    public void Recording(long frame, SpineMusicRow music)
    {
        _stamped[frame % Stamps] = Stopwatch.GetTimestamp();
        _musicState = music;
        if (!_hushed)
            return;
        _playing = music.Playing != 0;
        _song.Know(Stopwatch.GetTimestamp(), music.Seconds);
    }

    private void ResumeMusic()
    {
        _playing = _musicState.Playing != 0;
        Begin(_musicState.Seconds);
    }

    /// <summary>The song goes on from <paramref name="seconds"/> now, as fast as it plays.</summary>
    private void Begin(double seconds) =>
        _song.Begin(Stopwatch.GetTimestamp(), seconds, _playing && !_hushed ? _speed.Speed : 0, _lastMusicSeq);

    /// <summary>Plays the cues of the newest frame read back, once each; <paramref name="frame"/> is the one being recorded next.</summary>
    public void Play(IGpuBridge bridge, long frame)
    {
        // Touch the sound/music outboxes before any early return so frame 0 subscribes them for GPU readback;
        // otherwise a one-shot startup musicPlay() on frame 0 is skipped and wiped by sound_begin on frame 1.
        ReadOnlySpan<uint> count = bridge.ReadOutbox(Count);
        ReadOnlySpan<Cue> cues = bridge.ReadOutbox(Cues);
        ReadOnlySpan<MusicCommand> music = bridge.ReadOutbox(Music);
        ReadOnlySpan<uint> musicSeq = bridge.ReadOutbox(MusicSeq);
        ReadOnlySpan<MusicSpeed> speed = bridge.ReadOutbox(Speed);

        long written = bridge.OutboxFrame;
        if (written <= _lastFrame)
            return;
        if (_lastFrame >= 0)
            _missed += (int)(written - _lastFrame - 1);
        _lastFrame = written;

        int n = count.IsEmpty ? 0 : (int)Math.Min(count[0], (uint)cues.Length);
        long now = Stopwatch.GetTimestamp();
        for (int i = 0; i < n && !_hushed; i++)
        {
            Cue cue = cues[i];
            if (cue.Sound < FirstLoaded)
                _bank.Play((int)cue.Sound, cue.Volume, cue.Pitch, cue.Pan);
            else
                _loaded?.Play((int)(cue.Sound - FirstLoaded), cue.Volume, cue.Pitch, cue.Pan);
            if (cue.Frame < WarmupFrames)
                continue;
            double ms = Stopwatch.GetElapsedTime(_stamped[cue.Frame % Stamps], now).TotalMilliseconds;
            _cues++;
            _sum += ms;
            _least = Math.Min(_least, ms);
            _most = Math.Max(_most, ms);
            _framesSum += frame - cue.Frame;
        }

        Report(now);
        if (!speed.IsEmpty && speed[0] != _speed)
        {
            double at = Place();
            _speed = speed[0];
            ApplySpeed();
            Begin(at);
        }
        PlayMusicCommand(music, musicSeq);
    }

    private void ApplySpeed() => _music?.Track?.SetSpeed(_speed.Speed, _speed.ChangesPitch != 0);

    /// <summary>Does the world's last music command, once; a world back before its first has no music.</summary>
    private void PlayMusicCommand(ReadOnlySpan<MusicCommand> commands, ReadOnlySpan<uint> seqs)
    {
        if (commands.IsEmpty || seqs.IsEmpty || seqs[0] == _lastMusicSeq)
            return;
        _lastMusicSeq = seqs[0];
        MusicCommand cmd = commands[0];
        switch (cmd.Op)
        {
            case MusicPlay:
            case MusicPlaySong:
                Start(cmd);
                break;
            case MusicPause:
            {
                double at = Place();
                _playing = false;
                _music?.Pause();
                Begin(at);
                break;
            }
            case MusicResume:
            {
                double at = Place();
                _playing = true;
                if (!_hushed)
                    _music?.Resume();
                Begin(at);
                break;
            }
            case MusicSeek:
                _music?.Track?.Seek(cmd.Seconds);
                Begin(cmd.Seconds);
                break;
            default:
                _music?.Stop();
                _playing = false;
                Begin(0);
                break;
        }
        // A command a frame from before was told had been done: the track is loaded again, and stands where that frame had it.
        if (_hushed && _musicState.Seq == _lastMusicSeq)
            ResumeMusic();
    }

    private void Start(MusicCommand cmd)
    {
        _music?.Stop();
        _playing = false;
        Begin(cmd.Seconds);
        string? file = cmd.Op == MusicPlaySong
            ? SongKeys.File(cmd.KeyLo, cmd.KeyHi)
            : cmd.Sound < (uint)_files.Count ? _files[(int)cmd.Sound] : null;
        if (file is null)
        {
            Console.WriteLine(cmd.Op == MusicPlaySong
                ? $"[SpineSounds] no song in the catalog matches key {cmd.KeyLo:X8}{cmd.KeyHi:X8}: the song clock runs without it"
                : $"[SpineSounds] musicPlay sound index {cmd.Sound} out of range (files={_files.Count})");
            return;
        }
        _playing = true;
        _music ??= new MiniaudioTrackAudio(pathResolver: GamePaths.Full);
        if (!_music.Load(file, cmd.Volume))
        {
            Begin(cmd.Seconds);
            Console.WriteLine($"[SpineSounds] failed to load music track '{file}': the song clock runs without it");
            return;
        }
        _music.Track?.Seek(cmd.Seconds);
        ApplySpeed();
        if (!_hushed)
            _music.Resume();
        Begin(cmd.Seconds);
    }

    /// <summary>Where the music is for the frame about to run, whose input was read at <paramref name="at"/>, <paramref name="dt"/> after the last.</summary>
    public SpineMusicRow Now(long at, float dt)
    {
        if (_playing && _hushed)
            _song.Know(at, SongClock.Move(_song.Now(at), dt, _speed.Speed));
        else
            Hear();
        double seconds = _song.Now(at);
        if (_playing && _music is { Track: not null, LengthSeconds: > 0f and var length } && seconds >= length)
        {
            (seconds, _playing) = (length, false);
            Begin(length);
        }
        return new SpineMusicRow((float)seconds, _playing ? 1u : 0u, _lastMusicSeq);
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
    private void Hear()
    {
        if (_playing && !_hushed && _music?.Track is { IsPlaying: true } track)
            _song.Know(Stopwatch.GetTimestamp(), SongClock.Move(track.Clock.MixedPositionSeconds, -track.Clock.OutputLatencySeconds, _speed.Speed));
    }

    /// <summary>The seconds into the track being heard now.</summary>
    private double Place()
    {
        Hear();
        return _song.Now(Stopwatch.GetTimestamp());
    }

    /// <summary>Holds the world's sounds back while it is paused, stepped or run fast.</summary>
    public void Hush()
    {
        if (_hushed)
            return;
        double at = Place();
        _hushed = true;
        _music?.Pause();
        Begin(at);
    }

    /// <summary>The world plays again: its track goes on from where its last frame had it.</summary>
    public void Unhush()
    {
        if (!_hushed)
            return;
        double at = Place();
        _hushed = false;
        if (_playing && _music?.Track is { } track)
        {
            track.Seek(SongClock.Move(at, track.Clock.OutputLatencySeconds, _speed.Speed));
            _music.Resume();
        }
        Begin(at);
    }

    /// <summary>
    /// An earlier world was put back, whose music was at <paramref name="music"/>: goes on from there, deaf to what the frames
    /// before <paramref name="run"/> asked for.
    /// </summary>
    public void Put(SpineMusicRow music, long run)
    {
        bool playing = !_hushed;
        Hush();
        (_musicState, _lastMusicSeq, _lastFrame) = (music, music.Seq, run - 1);
        ResumeMusic();
        if (playing)
            Unhush();
    }

    /// <summary>Whether the world's sounds are held back (<see cref="Hush"/>).</summary>
    public bool Hushed => _hushed;

    public void StopMusic()
    {
        _music?.Stop();
        (_lastMusicSeq, _playing) = (0, false);
        Begin(0);
    }

    private void Report(long now)
    {
        if (Stopwatch.GetElapsedTime(_lastReport, now).TotalSeconds < ReportSeconds || (_cues == 0 && _missed == 0))
            return;
        _lastReport = now;
        Console.WriteLine(_cues == 0
            ? $"spine sounds: no cues, {_missed} readbacks missed"
            : $"spine sounds: {_cues} cues heard {_sum / _cues:0.0} ms after their frame was recorded " +
              $"(least {_least:0.0}, most {_most:0.0}), {(double)_framesSum / _cues:0.0} frames on average; " +
              $"{_missed} readbacks missed");
        _cues = _missed = 0;
        _sum = _most = 0;
        _least = double.MaxValue;
        _framesSum = 0;
    }

    public void Dispose()
    {
        _music?.Dispose();
        _music = null;
        _bank.Dispose();
        _loaded?.Dispose();
    }
}
