namespace Xanadu.Audio;

/// <summary>
/// <see cref="ITrackAudio"/> implementation backed by <see cref="AudioEngine"/> and <see cref="AudioTrack"/>.
/// Can either share a caller-owned <see cref="AudioEngine"/> + <see cref="AudioBus"/> (recommended)
/// or lazily create a private engine when constructed with no arguments.
/// </summary>
public sealed class MiniaudioTrackAudio(
    AudioEngine? engine = null,
    AudioBus? bus = null,
    Func<string, string>? pathResolver = null) : ITrackAudio
{
    private AudioEngine? _engine = engine;
    private readonly AudioBus? _bus = bus;
    private readonly bool _ownsEngine = engine is null;
    private readonly Func<string, string>? _pathResolver = pathResolver;
    private AudioTrack? _track;
    private bool _disposed;

    /// <summary>The active underlying <see cref="AudioTrack"/>, if loaded.</summary>
    public AudioTrack? Track => _track;

    public bool Play(string audioPath, float volume) =>
        Load(audioPath, volume) && Resume();

    public bool Load(string audioPath, float volume)
    {
        if (!EnsureEngine())
            return false;

        Stop();
        string resolved = _pathResolver is not null ? _pathResolver(audioPath) : audioPath;
        _track = _engine!.LoadTrack(resolved, _bus);
        if (_track is null)
            return false;

        _track.Volume = Math.Clamp(volume, 0f, 1f);
        return true;
    }

    public bool Resume()
    {
        if (_track is null)
            return false;

        _track.Play();
        return true;
    }

    public void Pause() => _track?.Pause();

    public void Seek(float seconds) => _track?.Seek(MathF.Max(0f, seconds));

    public void SetVolume(float volume)
    {
        if (_track is not null)
            _track.Volume = Math.Clamp(volume, 0f, 1f);
    }

    public void Stop()
    {
        if (_track is null)
            return;

        _track.Stop();
        _track.Dispose();
        _track = null;
    }

    public bool IsPlaying => _track is not null && _track.IsPlaying;

    public float RawPositionSeconds => _track is null ? 0f : (float)_track.Clock.RawPositionSeconds;

    public float PositionSeconds => _track is null ? 0f : (float)_track.Clock.PositionSeconds;

    public float LengthSeconds => _track is null ? 0f : (float)_track.LengthSeconds;

    public ulong ChunkFrames => _track is null ? 0UL : _track.Clock.ChunkFrames;

    public long Chunks => _track is null ? 0L : _track.Clock.Chunks;

    public uint SampleRate => _engine is null ? 0u : (uint)_engine.SampleRate;

    private bool EnsureEngine()
    {
        if (_disposed)
            return false;
        if (_engine is not null)
            return true;

        try
        {
            _engine = AudioEngine.Create(new AudioEngineOptions
            {
                Backend = AudioBackend.Auto,
                ShareMode = AudioShareMode.LowLatency,
                TargetPeriodMs = 4,
            });
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Stop();
        if (_ownsEngine && _engine is not null)
        {
            _engine.Dispose();
            _engine = null;
        }
    }
}
