namespace Xanadu.Audio;

/// <summary>
/// Authoritative, jitter-free, latency- and tempo-compensated rhythm-game clock for an <see cref="AudioTrack"/>.
/// Driven directly by the native audio callback's lock-free SeqLock snapshots.
/// </summary>
public sealed unsafe class AudioTrackClock
{
    private readonly nint _trackHandle;
    private double _lastMonotonic = double.NaN;
    private double _lastSmoothed = double.NaN;
    private const double SeekBackThresholdSeconds = 0.03d;

    internal AudioTrackClock(nint trackHandle) => _trackHandle = trackHandle;

    internal void ResetSmoothing()
    {
        _lastMonotonic = double.NaN;
        _lastSmoothed = double.NaN;
    }

    private NativeInterop.XaClockSnapshot ReadSnapshot()
    {
        NativeInterop.XaClockSnapshot snap = default;
        NativeInterop.TrackGetClock(_trackHandle, &snap);
        return snap;
    }

    /// <summary>Uninterpolated decoder cursor in seconds (negative during pre-roll).</summary>
    public double RawPositionSeconds => ReadSnapshot().RawPositionSeconds;

    /// <summary>Steady-line interpolated mixed position in seconds (monotonic during normal playback).</summary>
    public double MixedPositionSeconds
    {
        get
        {
            NativeInterop.XaClockSnapshot snap = ReadSnapshot();
            if (snap.IsPlaying == 0)
            {
                _lastMonotonic = double.NaN;
                return snap.MixedPositionSeconds;
            }

            double pos = snap.MixedPositionSeconds;
            if (!double.IsNaN(_lastMonotonic) && pos < _lastMonotonic && pos > _lastMonotonic - SeekBackThresholdSeconds)
                pos = _lastMonotonic;

            _lastMonotonic = pos;
            return pos;
        }
    }

    /// <summary>
    /// Optional 2nd-order PLL smoothed position in seconds, designed for ultra-smooth visual note scrolling,
    /// playheads, and audio-driven shaders at 240 Hz+ (zero steady-state lag, hard-snaps on Seek/Loop/Pause).
    /// <para>
    /// <b>Disclaimer:</b> Trades transient re-convergence time (~0.5–1.5 s after a real audio device stall or
    /// underrun) for minimal jitter. For authoritative input judgement windows, prefer
    /// <see cref="HeardPositionSeconds"/>.
    /// </para>
    /// </summary>
    public double SmoothedPositionSeconds
    {
        get
        {
            NativeInterop.XaClockSnapshot snap = ReadSnapshot();
            if (snap.IsPlaying == 0)
            {
                _lastSmoothed = double.NaN;
                return snap.SmoothedPositionSeconds;
            }

            double pos = snap.SmoothedPositionSeconds;
            if (!double.IsNaN(_lastSmoothed) && pos < _lastSmoothed && pos > _lastSmoothed - SeekBackThresholdSeconds)
                pos = _lastSmoothed;

            _lastSmoothed = pos;
            return pos;
        }
    }

    /// <summary>
    /// Playback position currently being heard at the speakers: <see cref="MixedPositionSeconds"/> minus
    /// hardware output latency and active time-stretcher algorithmic delay.
    /// </summary>
    public double HeardPositionSeconds => ReadSnapshot().HeardPositionSeconds;

    /// <summary>Alias for <see cref="MixedPositionSeconds"/>.</summary>
    public double PositionSeconds => MixedPositionSeconds;

    /// <summary>Playback position in integer microseconds.</summary>
    public long PositionMicros => (long)Math.Round(MixedPositionSeconds * 1_000_000d);

    public double OutputLatencySeconds => ReadSnapshot().OutputLatencySeconds;
    public double StretcherLatencySeconds => ReadSnapshot().StretcherLatencySeconds;
    public double EffectiveRate => ReadSnapshot().EffectiveRate;
    public ulong ChunkFrames => ReadSnapshot().ChunkFrames;
    public long Chunks => ReadSnapshot().Chunks;
    public int SampleRate => (int)ReadSnapshot().SampleRate;
    public bool IsPlaying => ReadSnapshot().IsPlaying != 0;
    public bool IsPreRoll => ReadSnapshot().IsPreRoll != 0;
}
