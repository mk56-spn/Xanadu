using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using Xanadu.Audio;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;

namespace Xanadu.Host;

/// <summary>
/// Plays what a world's <c>engine.sound</c> asks for: the cues its systems wrote, read back with the outboxes. Each cue
/// carries the frame it was asked in, and the frames are stamped as they are recorded, so every few seconds it prints
/// how long cues took from their frame being recorded to being heard here, and whether a readback was missed. A world's
/// first <see cref="WarmupFrames"/> frames aren't timed.
/// </summary>
internal sealed class SpineSounds : IDisposable
{
    /// <summary>The files of the plan's sounds, as the bank was made from them.</summary>
    private IReadOnlyList<string> _files = [];

    private readonly record struct Cue(uint Sound, uint Frame, float Volume, float Pitch, float Pan);
    private readonly record struct MusicCommand(uint Op, uint Sound, float Volume, float Seconds);

    private static readonly OutboxId<Cue> Cues = new("soundCues");
    private static readonly OutboxId<uint> Count = new("soundCount");
    private static readonly OutboxId<MusicCommand> Music = new("musicCmd");
    private static readonly OutboxId<uint> MusicSeq = new("musicSeq");
    private const int Stamps = 256;
    private const double ReportSeconds = 3;

    private const uint MusicPlay = 1;
    private const uint MusicStop = 2;
    private const uint MusicPause = 3;
    private const uint MusicResume = 4;
    private const uint MusicSeek = 5;

    /// <summary>
    /// Frames a world runs before its cues are timed: its start (compiling, loading, the first uploads) stalls frames,
    /// and would make the timing about that rather than about the readback. Their cues still play.
    /// </summary>
    private const uint WarmupFrames = 120;

    private SoundBank _bank = new([], pathResolver: GamePaths.Full);
    private MiniaudioTrackAudio? _music;
    private uint _lastMusicSeq;
    private readonly long[] _stamped = new long[Stamps];
    private long _heard = -1, _lastReport = Stopwatch.GetTimestamp();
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
        _music?.Stop();
        _lastMusicSeq = 0;
        _bank.Dispose();
        (_files, _bank) = (files, new SoundBank([.. files], pathResolver: GamePaths.Full));
    }

    /// <summary>Frame <paramref name="frame"/> is being recorded now: what its cues are timed from.</summary>
    public void Recording(long frame) => _stamped[frame % Stamps] = Stopwatch.GetTimestamp();

    /// <summary>Plays the cues of the newest frame read back, once each; <paramref name="frame"/> is the one being recorded next.</summary>
    public void Hear(IGpuBridge bridge, long frame)
    {
        // Touch the sound/music outboxes before any early return so frame 0 subscribes them for GPU readback;
        // otherwise a one-shot startup musicPlay() on frame 0 is skipped and wiped by sound_begin on frame 1.
        ReadOnlySpan<uint> count = bridge.ReadOutbox(Count);
        ReadOnlySpan<Cue> cues = bridge.ReadOutbox(Cues);
        ReadOnlySpan<MusicCommand> music = bridge.ReadOutbox(Music);
        ReadOnlySpan<uint> musicSeq = bridge.ReadOutbox(MusicSeq);

        long written = bridge.OutboxFrame;
        if (written <= _heard)
            return;
        if (_heard >= 0)
            _missed += (int)(written - _heard - 1);
        _heard = written;

        int n = count.IsEmpty ? 0 : (int)Math.Min(count[0], (uint)cues.Length);
        long now = Stopwatch.GetTimestamp();
        for (int i = 0; i < n; i++)
        {
            Cue cue = cues[i];
            _bank.Play((int)cue.Sound, cue.Volume, cue.Pitch, cue.Pan);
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
        HearMusic(music, musicSeq);
    }

    private void HearMusic(ReadOnlySpan<MusicCommand> commands, ReadOnlySpan<uint> seqs)
    {
        if (commands.IsEmpty || commands[0].Op == 0)
            return;
        uint seq = seqs.IsEmpty ? 0u : seqs[0];
        if (seq != 0u && seq == _lastMusicSeq)
            return;
        _lastMusicSeq = seq;

        MusicCommand cmd = commands[0];
        switch (cmd.Op)
        {
            case MusicPlay:
                if (cmd.Sound >= (uint)_files.Count)
                {
                    Console.WriteLine($"[SpineSounds] musicPlay sound index {cmd.Sound} out of range (files={_files.Count})");
                    break;
                }
                _music ??= new MiniaudioTrackAudio(pathResolver: GamePaths.Full);
                if (_music.Load(_files[(int)cmd.Sound], cmd.Volume))
                {
                    if (cmd.Seconds > 0f)
                        _music.Seek(cmd.Seconds);
                    _music.Resume();
                }
                else
                {
                    Console.WriteLine($"[SpineSounds] failed to load music track '{_files[(int)cmd.Sound]}'");
                }
                break;
            case MusicStop:
                _music?.Stop();
                break;
            case MusicPause:
                _music?.Pause();
                break;
            case MusicResume:
                _music?.Resume();
                break;
            case MusicSeek:
                _music?.Seek(cmd.Seconds);
                break;
        }
    }

    public void StopMusic()
    {
        _music?.Stop();
        _lastMusicSeq = 0;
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
    }
}
