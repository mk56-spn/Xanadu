namespace Xanadu.Audio;

/// <summary>
/// Plays a fixed set of short sounds using shared immutable <see cref="AudioSample"/>s on a high-polyphony
/// <see cref="AudioBus"/> voice pool. Each sound is decoded once (never duplicated per voice) and can overlap
/// cleanly with smart voice stealing, cut groups, and micro-window deduplication.
/// </summary>
public sealed class SoundBank(
    string[] files,
    AudioEngine? engine = null,
    AudioBus? bus = null,
    Func<string, string>? pathResolver = null) : IDisposable
{
    private const float BaseVolume = 0.6f;

    private readonly string[] _files = files;
    private readonly Func<string, string>? _pathResolver = pathResolver;
    private readonly bool _ownsEngine = engine is null;
    private AudioEngine? _engine = engine;
    private AudioBus? _bus = bus;
    private bool _engineFailed;
    private bool _disposed;
    private readonly AudioSample?[] _samples = new AudioSample?[files.Length];
    private readonly bool[] _failed = new bool[files.Length];

    /// <summary>Plays the sound at <paramref name="index"/> with volume, pitch, pan, optional cut group, and dedup window.</summary>
    public void Play(
        int index,
        float volume = 1f,
        float pitch = 1f,
        float pan = 0f,
        int cutGroup = 0,
        double dedupWindowMs = 0d)
    {
        if ((uint)index >= (uint)_files.Length || !EnsureEngine() || !EnsureLoaded(index))
            return;

        AudioSample sample = _samples[index]!;
        AudioBus bus = _bus ?? _engine!.MasterBus;
        bus.Play(
            sample,
            volume: BaseVolume * Math.Clamp(volume, 0f, 1f),
            pitch: Math.Clamp(pitch, 0.25f, 4f),
            pan: float.IsFinite(pan) ? Math.Clamp(pan, -1f, 1f) : 0f,
            cutGroup: cutGroup,
            dedupWindowMs: dedupWindowMs);
    }

    /// <summary>Starts the engine and decodes every sound up front so the first hit never stalls.</summary>
    public void Prepare()
    {
        if (!EnsureEngine())
            return;

        for (int i = 0; i < _files.Length; i++)
            EnsureLoaded(i);
    }

    private bool EnsureLoaded(int index)
    {
        if (_samples[index] is not null)
            return true;
        if (_failed[index])
            return false;

        string path = _pathResolver is not null ? _pathResolver(_files[index]) : _files[index];
        AudioSample? sample = _engine!.LoadSample(path);
        if (sample is null)
        {
            _failed[index] = true;
            return false;
        }

        _samples[index] = sample;
        return true;
    }

    private bool EnsureEngine()
    {
        if (_engine is not null)
            return true;
        if (_disposed || _engineFailed)
            return false;

        try
        {
            _engine = AudioEngine.Create(new AudioEngineOptions
            {
                Backend = AudioBackend.Auto,
                ShareMode = AudioShareMode.LowLatency,
                TargetPeriodMs = 4,
            });
            _bus = _engine.CreateBus("SoundBank", volume: 1f, maxVoices: 64);
            return true;
        }
        catch (InvalidOperationException)
        {
            _engineFailed = true;
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        for (int i = 0; i < _samples.Length; i++)
        {
            _samples[i]?.Dispose();
            _samples[i] = null;
        }

        if (_ownsEngine)
        {
            _bus?.Dispose();
            _engine?.Dispose();
            _bus = null;
            _engine = null;
        }
    }
}
