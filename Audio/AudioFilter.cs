namespace Xanadu.Audio;

/// <summary>
/// Biquad DSP filter controller attached to an <see cref="AudioTrack"/> or <see cref="AudioBus"/>.
/// Supports instant updates or sample-accurate parameter slides (e.g. pause-menu low-pass muffling).
/// </summary>
public sealed class AudioFilter
{
    private readonly nint _handle;
    private readonly bool _isTrack;

    public AudioFilterType Type { get; private set; } = AudioFilterType.Bypass;
    public float CutoffHz { get; private set; } = 20000f;
    public float Q { get; private set; } = 0.70710678f;
    public float GainDb { get; private set; }

    internal AudioFilter(nint handle, bool isTrack)
    {
        _handle = handle;
        _isTrack = isTrack;
    }

    public void Set(
        AudioFilterType type,
        float cutoffHz,
        float q = 0.70710678f,
        float gainDb = 0f,
        double durationSeconds = 0d,
        AudioEasing easing = AudioEasing.Linear)
    {
        Type = type;
        CutoffHz = cutoffHz;
        Q = q;
        GainDb = gainDb;
        if (_isTrack)
            NativeInterop.TrackSetFilter(_handle, (int)type, cutoffHz, q, gainDb, durationSeconds, (int)easing);
        else
            NativeInterop.BusSetFilter(_handle, (int)type, cutoffHz, q, gainDb, durationSeconds, (int)easing);
    }

    /// <summary>Smoothly slides a low-pass filter to <paramref name="cutoffHz"/> (e.g. pause muffling).</summary>
    public void SlideCutoff(float cutoffHz, double durationSeconds = 0.25d, AudioEasing easing = AudioEasing.EaseOut)
    {
        AudioFilterType type = Type == AudioFilterType.Bypass ? AudioFilterType.LowPass : Type;
        Set(type, cutoffHz, Q, GainDb, durationSeconds, easing);
    }

    /// <summary>Disables the filter (zero-latency bypass).</summary>
    public void Bypass() => Set(AudioFilterType.Bypass, 20000f, 0.70710678f, 0f, 0d);
}
