using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using Xanadu.Audio;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Spine;

namespace Xanadu.Host;

/// <summary>
/// Plays what a world's <c>engine.sound</c> and <c>engine.sources</c> ask for, read back with the outboxes. A sound asked for has a number
/// and stays in the world's ring until 256 more have come, so each plays once however many readbacks are missed; the sounds that go on
/// (<see cref="SourceVoices"/>), the groups (<see cref="SoundMixer"/>) and the music (<see cref="SpineMusic"/>) are said anew each frame.
/// <para>
/// Every few seconds it prints how long sounds took from their frame being recorded to being played here, and how many readbacks were
/// missed. A world held or run off the clock is <see cref="Hush"/>ed: its sounds aren't played.
/// </para>
/// </summary>
internal sealed class SpineSounds : IDisposable
{
    private readonly record struct Cue(uint Sound, uint Frame, float Volume, float Pitch, float Pan, uint Group, float SongTime, uint SongCommand);

    private static readonly OutboxId<Cue> Cues = new("soundCues");
    private static readonly OutboxId<uint> Count = new("soundCount");
    private static readonly OutboxId<SoundMixer.Group> Groups = new("soundGroups");
    private static readonly OutboxId<SpineMusic.Command> Commands = new("musicCmd");
    private static readonly OutboxId<uint> CommandCount = new("musicSeq");
    private static readonly OutboxId<SpineMusic.Control> Control = new("musicControl");
    private const int Stamps = 256;
    private const double ReportSeconds = 3;

    /// <summary>A sound at 1 plays at this much of its file, which leaves room for several at once and the song.</summary>
    public const float Loudest = 0.6f;

    /// <summary>
    /// Frames a world runs before its sounds are timed: its start (compiling, loading, the first uploads) stalls frames,
    /// and would make the timing about that rather than about the readback. They still play.
    /// </summary>
    private const uint WarmupFrames = 120;

    /// <summary>The number of the first sound a world's files brought (<c>engine.sound</c>'s <c>LoadedSounds</c>); those the program names are below it.</summary>
    private const uint FirstLoaded = 0x10000;

    private readonly SoundMixer _mixer;
    private readonly SpineMusic _music;
    private readonly SourceVoices _sources;
    private IReadOnlyList<string> _files = [];
    private SoundBank _bank;
    private SoundBank? _loaded;

    /// <summary>How many of the world's sounds were heard; null when that is the first frame's to say, after an earlier world was put back.</summary>
    private uint? _heard = 0;
    private readonly long[] _stamped = new long[Stamps];
    private long _lastFrame = -1, _lastReport = Stopwatch.GetTimestamp();
    private int _cues, _missed, _lost;
    private double _sum, _least = double.MaxValue, _most;
    private long _framesSum;

    /// <param name="open">Opens the engine at the first sound; the computer's own output unless a test says otherwise.</param>
    public SpineSounds(Func<AudioEngine?>? open = null)
    {
        _mixer = new SoundMixer(open ?? SoundMixer.OpenDevice);
        _music = new SpineMusic(_mixer);
        _sources = new SourceVoices(_mixer, Sample);
        _bank = Bank([]);
    }

    /// <summary>A bank of these files for this world's engine, to be given to <see cref="Load"/>. Callable from any thread.</summary>
    public SoundBank Bank(IReadOnlyList<string> files) => new(files, () => _mixer.Engine, GamePaths.Full);

    /// <summary>
    /// The sounds a plan declares (<c>sound Name = "file";</c>, numbered in program order): the bank is made again when
    /// they differ from the last plan's, and keeps its decoded sounds when they don't.
    /// </summary>
    public void Use(IReadOnlyList<string> files)
    {
        if (files.SequenceEqual(_files))
            return;
        Stop();
        _bank.Dispose();
        (_files, _music.Files, _bank) = (files, files, Bank([.. files]));
    }

    /// <summary>The sounds of the files the world opened last, in place of those before.</summary>
    public void Load(SoundBank sounds)
    {
        _loaded?.Dispose();
        _loaded = sounds;
    }

    private AudioSample? Sample(uint sound) => sound < FirstLoaded ? _bank[sound] : _loaded?[sound - FirstLoaded];

    /// <summary>Frame <paramref name="frame"/> is being recorded now, told <paramref name="music"/>: what its sounds are timed from.</summary>
    public void Recording(long frame, SpineMusicRow music)
    {
        _stamped[frame % Stamps] = Stopwatch.GetTimestamp();
        _music.Recording(music);
    }

    /// <summary>Does what the newest frame read back says, and what those before it said that weren't; <paramref name="frame"/> is the one being recorded next.</summary>
    public void Play(IGpuBridge bridge, long frame)
    {
        // Read before any early return: that is what has the outboxes copied back from the first frame on.
        ReadOnlySpan<uint> count = bridge.ReadOutbox(Count);
        ReadOnlySpan<Cue> cues = bridge.ReadOutbox(Cues);
        ReadOnlySpan<SoundMixer.Group> groups = bridge.ReadOutbox(Groups);
        ReadOnlySpan<SpineMusic.Command> commands = bridge.ReadOutbox(Commands);
        ReadOnlySpan<uint> given = bridge.ReadOutbox(CommandCount);
        ReadOnlySpan<SpineMusic.Control> control = bridge.ReadOutbox(Control);
        SourceVoices.Asked sources = SourceVoices.Read(bridge);

        long written = bridge.OutboxFrame;
        if (written <= _lastFrame)
            return;
        if (_lastFrame >= 0)
            _missed += (int)(written - _lastFrame - 1);
        _lastFrame = written;

        _mixer.Say(groups);
        // The music first: a sound at a time of a song may come with the song.
        if (!commands.IsEmpty && !given.IsEmpty && !control.IsEmpty)
            _music.Hear(commands, given[0], control[0]);
        if (count.Length >= 2 && !cues.IsEmpty)
            Play(cues, count[1], count[0], frame);
        if (!Hushed)
            _sources.Hear(sources);
        Report(Stopwatch.GetTimestamp());
    }

    /// <summary>Plays the sounds not heard yet of those up to number <paramref name="asked"/>, in the order asked; the frame began at <paramref name="before"/>.</summary>
    private void Play(ReadOnlySpan<Cue> cues, uint before, uint asked, long frame)
    {
        // A world whose count is behind began again.
        uint from = _heard is { } heard && heard <= before ? heard : before;
        _heard = asked;
        if (Hushed)
            return;
        if (asked - from > cues.Length)
        {
            _lost += (int)(asked - from) - cues.Length;
            from = asked - (uint)cues.Length;
        }
        long now = Stopwatch.GetTimestamp();
        for (uint n = from; n < asked; n++)
        {
            Cue cue = cues[(int)(n % cues.Length)];
            Play(cue);
            if (cue.Frame < WarmupFrames)
                continue;
            double ms = Stopwatch.GetElapsedTime(_stamped[cue.Frame % Stamps], now).TotalMilliseconds;
            _cues++;
            _sum += ms;
            _least = Math.Min(_least, ms);
            _most = Math.Max(_most, ms);
            _framesSum += frame - cue.Frame;
        }
    }

    private void Play(Cue cue)
    {
        if (Sample(cue.Sound) is not { } sample || _mixer.Bus(cue.Group) is not { } bus)
            return;
        var how = new AudioPlayOptions(Loudest * Math.Clamp(cue.Volume, 0f, 1f), Math.Clamp(cue.Pitch, 0.25f, 4f), cue.Pan);
        if (cue.SongCommand != 0)
        {
            if (cue.SongCommand != _music.PlacedBy)
                return;
            if (_music.Track is { } track)
                how = how with { OnTrack = track, TrackSeconds = cue.SongTime };
            else if (_music.Until(cue.SongTime) is { } wait)
                how = how with { DelaySeconds = Math.Max(0, wait) };
            else
                return;
        }
        bus.Play(sample, how);
    }

    /// <summary>Where the music is for the frame about to run, whose input was read at <paramref name="at"/>, <paramref name="dt"/> after the last.</summary>
    public SpineMusicRow Now(long at, float dt) => _music.Now(at, dt);

    /// <summary>Where the music was at <paramref name="at"/>, and the last of the world's commands done by then.</summary>
    public (float Seconds, uint Command) At(long at) => _music.At(at);

    /// <summary>Whether the world's sounds are held back.</summary>
    public bool Hushed => _music.Hushed;

    /// <summary>Holds the world's sounds back while it is paused, stepped or run fast.</summary>
    public void Hush()
    {
        _music.Hush();
        _sources.Stop();
    }

    /// <summary>The world plays again.</summary>
    public void Unhush() => _music.Unhush();

    /// <summary>
    /// An earlier world was put back, whose music was at <paramref name="music"/>: goes on from there, deaf to what the frames
    /// before <paramref name="run"/> asked for.
    /// </summary>
    public void Put(SpineMusicRow music, long run)
    {
        bool playing = !Hushed;
        Hush();
        (_lastFrame, _heard) = (run - 1, null);
        _music.Put(music);
        if (playing)
            Unhush();
    }

    /// <summary>Nothing sounds, as before a world's first frame.</summary>
    public void Stop()
    {
        _music.Stop();
        _sources.Stop();
        _mixer.Reset();
        _heard = 0;
    }

    private void Report(long now)
    {
        if (Stopwatch.GetElapsedTime(_lastReport, now).TotalSeconds < ReportSeconds || (_cues == 0 && _missed == 0 && _lost == 0))
            return;
        _lastReport = now;
        string late = $"{_missed} readbacks missed" + (_lost > 0 ? $", {_lost} sounds lost: more than 256 came between two readbacks" : "");
        Console.WriteLine(_cues == 0
            ? $"spine sounds: none, {late}"
            : $"spine sounds: {_cues} played {_sum / _cues:0.0} ms after their frame was recorded " +
              $"(least {_least:0.0}, most {_most:0.0}), {(double)_framesSum / _cues:0.0} frames on average; {late}");
        _cues = _missed = _lost = 0;
        _sum = _most = 0;
        _least = double.MaxValue;
        _framesSum = 0;
    }

    public void Dispose()
    {
        Stop();
        _bank.Dispose();
        _loaded?.Dispose();
        _mixer.Dispose();
    }
}
