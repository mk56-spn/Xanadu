namespace Xanadu.Audio;

/// <summary>
/// A mixing bus with its own volume/pan automation, Biquad filter, real-time <see cref="AudioTap"/>,
/// and dynamic high-polyphony voice pool for <see cref="AudioSample"/> playback.
/// </summary>
public sealed unsafe class AudioBus : IDisposable
{
    private readonly AudioEngine _engine;
    private readonly bool _isMaster;
    private nint _handle;
    private bool _disposed;

    public string Name { get; }
    public AudioFilter Filter { get; }
    public AudioFilter LowPassFilter => Filter;
    public AudioTap Tap { get; }

    internal nint Handle => _handle;

    internal AudioBus(AudioEngine engine, nint handle, string name, bool isMaster)
    {
        _engine = engine;
        _handle = handle;
        Name = name;
        _isMaster = isMaster;
        Filter = new AudioFilter(handle, isTrack: false);
        Tap = new AudioTap(handle, isTrack: false);
    }

    public float Volume
    {
        get => _disposed ? 0f : NativeInterop.BusGetVolume(_handle);
        set => SlideVolume(value, 0d);
    }

    public float Pan
    {
        get => _disposed ? 0f : NativeInterop.BusGetPan(_handle);
        set => SlidePan(value, 0d);
    }

    public bool Muted
    {
        get => !_disposed && NativeInterop.BusGetMuted(_handle) != 0;
        set
        {
            if (!_disposed)
                NativeInterop.BusSetMuted(_handle, value ? 1 : 0);
        }
    }

    public int MaxVoices
    {
        get => _disposed ? 0 : (int)NativeInterop.BusGetMaxVoices(_handle);
        set
        {
            if (!_disposed)
                NativeInterop.BusSetMaxVoices(_handle, (uint)Math.Max(1, value));
        }
    }

    public int ActiveVoices => _disposed ? 0 : (int)NativeInterop.BusGetActiveVoices(_handle);

    public void SlideVolume(float targetVolume, double durationSeconds, AudioEasing easing = AudioEasing.Linear)
    {
        if (!_disposed)
            NativeInterop.BusSetVolume(_handle, targetVolume, durationSeconds, (int)easing);
    }

    public void SlidePan(float targetPan, double durationSeconds, AudioEasing easing = AudioEasing.Linear)
    {
        if (!_disposed)
            NativeInterop.BusSetPan(_handle, targetPan, durationSeconds, (int)easing);
    }

    /// <summary>Plays a shared <see cref="AudioSample"/> immediately on this bus's voice pool.</summary>
    public void Play(
        AudioSample sample,
        float volume = 1f,
        float pitch = 1f,
        float pan = 0f,
        int cutGroup = 0,
        int priority = 0,
        double dedupWindowMs = 0d) =>
        Play(sample, new AudioPlayOptions(volume, pitch, pan, cutGroup, priority, 0d, dedupWindowMs));

    /// <summary>Schedules a shared <see cref="AudioSample"/> on an exact future PCM frame.</summary>
    public void PlayAt(
        AudioSample sample,
        double delaySeconds,
        float volume = 1f,
        float pitch = 1f,
        float pan = 0f,
        int cutGroup = 0,
        int priority = 0) =>
        Play(sample, new AudioPlayOptions(volume, pitch, pan, cutGroup, priority, Math.Max(0d, delaySeconds)));

    /// <summary>Plays a shared <see cref="AudioSample"/> with full <see cref="AudioPlayOptions"/>.</summary>
    public void Play(AudioSample sample, AudioPlayOptions options)
    {
        if (_disposed || sample.IsDisposed)
            return;

        var native = new NativeInterop.XaPlayOptions
        {
            Volume = options.Volume,
            Pitch = options.Pitch,
            Pan = options.Pan,
            CutGroup = options.CutGroup,
            Priority = options.Priority,
            DelaySeconds = options.DelaySeconds,
            DedupWindowMs = options.DedupWindowMs,
            Id = options.Id,
            Loop = options.Loop ? 1 : 0,
            FadeInSeconds = options.FadeInSeconds,
            TrackId = options.OnTrack?.Id ?? 0,
            TrackSeconds = options.TrackSeconds,
        };
        NativeInterop.BusPlaySample(_handle, sample.Handle, &native);
    }

    /// <summary>
    /// Lowers this bus to <paramref name="gain"/> while anything is heard on <paramref name="by"/>: down in <paramref name="attack"/> seconds, and
    /// up again in <paramref name="release"/> once that has been quiet for <paramref name="hold"/>. Null ends it.
    /// </summary>
    public void Duck(AudioBus? by, float gain = 1f, double attack = 0.02, double hold = 0.1, double release = 0.3)
    {
        if (!_disposed)
            NativeInterop.BusSetDuck(_handle, by?._handle ?? 0, gain, attack, hold, release);
    }

    public void StopAll()
    {
        if (!_disposed)
            NativeInterop.BusStopAll(_handle);
    }

    public void StopCutGroup(int cutGroup)
    {
        if (!_disposed && cutGroup != 0)
            NativeInterop.BusStopCutGroup(_handle, cutGroup);
    }

    public void Dispose()
    {
        if (_disposed || _isMaster)
            return;

        _disposed = true;
        _ = _engine;
        if (_handle != 0)
        {
            NativeInterop.BusDestroy(_handle);
            _handle = 0;
        }
    }
}
