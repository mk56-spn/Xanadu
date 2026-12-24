namespace Xanadu.Audio;

/// <summary>Audio backend selection.</summary>
public enum AudioBackend
{
    Auto = 0,
    Wasapi = 1,
    PipeWire = 2,
    PulseAudio = 3,
    Alsa = 4,
    CoreAudio = 5,
    Null = 6,
    Asio = 7,
}

/// <summary>Device sharing / latency mode.</summary>
public enum AudioShareMode
{
    Shared = 0,
    LowLatency = 1,
    Exclusive = 2,
}

/// <summary>Easing curve for sample-accurate parameter slides.</summary>
public enum AudioEasing
{
    Linear = 0,
    EaseIn = 1,
    EaseOut = 2,
    EaseInOut = 3,
    Exponential = 4,
}

/// <summary>Built-in 2nd-order Biquad DSP filter types.</summary>
public enum AudioFilterType
{
    Bypass = 0,
    LowPass = 1,
    HighPass = 2,
    BandPass = 3,
    PeakEq = 4,
    LowShelf = 5,
    HighShelf = 6,
}

/// <summary>Known container/codec hints for stream loading.</summary>
public enum AudioFormat
{
    Auto = 0,
    Wav = 1,
    Flac = 2,
    Mp3 = 3,
    Ogg = 4,
    Opus = 5,
}

/// <summary>Type of asynchronous event raised by the audio thread.</summary>
public enum AudioEventType
{
    None = 0,
    TrackEnded = 1,
    TrackLooped = 2,
    TrackMarker = 3,
    DeviceChanged = 4,
    DeviceLost = 5,
}

/// <summary>Optional logger injected into <see cref="AudioEngine"/> so Xanadu.Audio has zero game dependencies.</summary>
public interface IAudioLogger
{
    void Info(string message);
    void Warn(string message);
    void Error(string message);
}

/// <summary>Default no-op logger.</summary>
public sealed class NullAudioLogger : IAudioLogger
{
    public static readonly NullAudioLogger Instance = new();
    public void Info(string message) { }
    public void Warn(string message) { }
    public void Error(string message) { }
}

/// <summary>Configuration for creating an <see cref="AudioEngine"/>.</summary>
public sealed class AudioEngineOptions
{
    public AudioBackend Backend { get; init; } = AudioBackend.Auto;
    public AudioShareMode ShareMode { get; init; } = AudioShareMode.LowLatency;
    public int SampleRate { get; init; } = 48000;
    public int TargetPeriodMs { get; init; } = 4;
    public bool AllowFallback { get; init; } = true;
    public bool EnableMasterLimiter { get; init; } = true;
    public string? DeviceId { get; init; }
    public IAudioLogger? Logger { get; init; }
}

/// <summary>Information about an OS audio playback device.</summary>
public readonly record struct AudioDeviceInfo(
    string Id,
    string Name,
    bool IsDefault,
    AudioBackend Backend,
    int PreferredSampleRate,
    int Channels);

/// <summary>
/// Options for triggering a voice from an <see cref="AudioSample"/>. <see cref="Id"/> names it for <see cref="AudioEngine.SetVoice"/> and
/// <see cref="AudioEngine.StopVoice"/>. With <see cref="OnTrack"/> it starts at <see cref="TrackSeconds"/> of that track to the sample, whatever
/// the track's speed, pauses and seeks until then; one asked for more than 0.1 s late, or whose track is disposed of first, isn't heard.
/// </summary>
public readonly record struct AudioPlayOptions(
    float Volume = 1f,
    float Pitch = 1f,
    float Pan = 0f,
    int CutGroup = 0,
    int Priority = 0,
    double DelaySeconds = 0d,
    double DedupWindowMs = 0d,
    ulong Id = 0,
    bool Loop = false,
    double FadeInSeconds = 0d,
    AudioTrack? OnTrack = null,
    double TrackSeconds = 0d);

/// <summary>Event emitted from the audio callback and delivered via <see cref="AudioEngine.PollEvents"/>.</summary>
public readonly record struct AudioEvent(
    AudioEventType Type,
    ulong TrackId,
    int MarkerId,
    double PositionSeconds);
