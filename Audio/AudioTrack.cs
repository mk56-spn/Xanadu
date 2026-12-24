namespace Xanadu.Audio;

/// <summary>
/// Streaming music track with sample-accurate clock, negative pre-roll, A–B looping,
/// resampling <see cref="Rate"/>, pitch-preserving Signalsmith Stretch <see cref="Tempo"/>/<see cref="Semitones"/>,
/// Biquad filtering, parameter slides, markers, and live <see cref="AudioTap"/>.
/// </summary>
public sealed class AudioTrack : IDisposable
{
    private readonly AudioEngine _engine;
    private nint _handle;
    private bool _disposed;

    public ulong Id { get; }
    public double LengthSeconds { get; }
    public AudioTrackClock Clock { get; }
    public AudioFilter Filter { get; }
    public AudioFilter LowPassFilter => Filter;
    public AudioTap Tap { get; }

    public event Action? OnEnded;
    public event Action<double>? OnLooped;
    public event Action<int, double>? OnMarker;

    internal AudioTrack(AudioEngine engine, nint handle)
    {
        _engine = engine;
        _handle = handle;
        Id = NativeInterop.TrackGetId(handle);
        LengthSeconds = NativeInterop.TrackGetLengthSeconds(handle);
        Clock = new AudioTrackClock(handle);
        Filter = new AudioFilter(handle, isTrack: true);
        Tap = new AudioTap(handle, isTrack: true);
    }

    public bool IsPlaying => !_disposed && Clock.IsPlaying;

    public float Volume
    {
        get => _disposed ? 0f : NativeInterop.TrackGetVolume(_handle);
        set => SlideVolume(value, 0d);
    }

    public float Pan
    {
        get => _disposed ? 0f : NativeInterop.TrackGetPan(_handle);
        set => SlidePan(value, 0d);
    }

    /// <summary>Resampling playback speed + pitch (e.g. 1.5 for Nightcore, zero added latency).</summary>
    public double Rate
    {
        get => _disposed ? 1d : NativeInterop.TrackGetRate(_handle);
        set => SlideRate(value, 0d);
    }

    /// <summary>Pitch-preserving time-stretch speed (0.25–4.0x via Signalsmith Stretch; bypassed at 1.0x).</summary>
    public double Tempo
    {
        get => _disposed ? 1d : NativeInterop.TrackGetTempo(_handle);
        set
        {
            if (!_disposed)
                NativeInterop.TrackSetTempo(_handle, value);
        }
    }

    /// <summary>Independent pitch transposition in semitones (-24 to +24; the stretcher is bypassed when Tempo=1, Semitones=0).</summary>
    public double Semitones
    {
        get => _disposed ? 0d : NativeInterop.TrackGetSemitones(_handle);
        set
        {
            if (!_disposed)
                NativeInterop.TrackSetSemitones(_handle, value);
        }
    }

    /// <summary>
    /// Plays at <paramref name="speed"/> from where the track is: with its pitch along (Nightcore), or without
    /// (Double Time, Half Time).
    /// </summary>
    public void SetSpeed(double speed, bool changesPitch) =>
        (Rate, Tempo) = changesPitch ? (speed, 1d) : (1d, speed);

    public void Play()
    {
        if (_disposed)
            return;
        Clock.ResetSmoothing();
        NativeInterop.TrackPlay(_handle);
    }

    /// <summary>
    /// Starts playback from <paramref name="startSeconds"/>. Negative values (e.g. -2.5) run a sample-accurate
    /// pre-roll on the engine clock and trigger audio on the exact hardware PCM frame corresponding to 0.0s.
    /// </summary>
    public void PlayFrom(double startSeconds)
    {
        if (_disposed)
            return;
        Clock.ResetSmoothing();
        NativeInterop.TrackPlayFrom(_handle, startSeconds);
    }

    public void Pause()
    {
        if (_disposed)
            return;
        Clock.ResetSmoothing();
        NativeInterop.TrackPause(_handle);
    }

    public void Resume() => Play();

    public void Stop()
    {
        if (_disposed)
            return;
        Clock.ResetSmoothing();
        NativeInterop.TrackStop(_handle);
    }

    public void Seek(double seconds)
    {
        if (_disposed)
            return;
        Clock.ResetSmoothing();
        NativeInterop.TrackSeek(_handle, seconds);
    }

    /// <summary>Enables sample-accurate A–B looping inside the audio callback.</summary>
    public void SetLoop(double startSeconds, double endSeconds)
    {
        if (!_disposed)
            NativeInterop.TrackSetLoop(_handle, startSeconds, endSeconds);
    }

    public void ClearLoop()
    {
        if (!_disposed)
            NativeInterop.TrackClearLoop(_handle);
    }

    public void SlideVolume(float targetVolume, double durationSeconds, AudioEasing easing = AudioEasing.Linear)
    {
        if (!_disposed)
            NativeInterop.TrackSetVolume(_handle, targetVolume, durationSeconds, (int)easing);
    }

    /// <summary>Ends the voices that still wait for a time in this track (<see cref="AudioPlayOptions.OnTrack"/>).</summary>
    public void DropWaiting()
    {
        if (!_disposed)
            NativeInterop.TrackDropWaiting(_handle);
    }

    /// <summary>Dies away in <paramref name="seconds"/> and plays no more after.</summary>
    public void FadeOut(double seconds)
    {
        if (!_disposed)
            NativeInterop.TrackFadeOut(_handle, seconds);
    }

    public void SlidePan(float targetPan, double durationSeconds, AudioEasing easing = AudioEasing.Linear)
    {
        if (!_disposed)
            NativeInterop.TrackSetPan(_handle, targetPan, durationSeconds, (int)easing);
    }

    public void SlideRate(double targetRate, double durationSeconds, AudioEasing easing = AudioEasing.Linear)
    {
        if (!_disposed)
            NativeInterop.TrackSetRate(_handle, targetRate, durationSeconds, (int)easing);
    }

    public int AddMarker(double positionSeconds) =>
        _disposed ? 0 : NativeInterop.TrackAddMarker(_handle, positionSeconds);

    public void ClearMarkers()
    {
        if (!_disposed)
            NativeInterop.TrackClearMarkers(_handle);
    }

    internal void DispatchEvent(AudioEvent ev)
    {
        switch (ev.Type)
        {
            case AudioEventType.TrackEnded:
                OnEnded?.Invoke();
                break;
            case AudioEventType.TrackLooped:
                Clock.ResetSmoothing();
                OnLooped?.Invoke(ev.PositionSeconds);
                break;
            case AudioEventType.TrackMarker:
                OnMarker?.Invoke(ev.MarkerId, ev.PositionSeconds);
                break;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _engine.UnregisterTrack(Id);
        if (_handle != 0)
        {
            NativeInterop.TrackDestroy(_handle);
            _handle = 0;
        }
    }
}
