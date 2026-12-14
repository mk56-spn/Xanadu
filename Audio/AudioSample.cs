namespace Xanadu.Audio;

/// <summary>
/// Immutable, decoded PCM audio asset resampled to the engine's sample rate.
/// Can be played simultaneously across unlimited voices on any <see cref="AudioBus"/>.
/// </summary>
public sealed unsafe class AudioSample : IDisposable
{
    private nint _handle;
    private bool _disposed;

    internal nint Handle => _handle;
    internal bool IsDisposed => _disposed;

    public ulong FrameCount { get; }
    public int SampleRate { get; }
    public int Channels { get; }
    public double DurationSeconds { get; }

    internal AudioSample(nint handle)
    {
        _handle = handle;
        NativeInterop.XaSampleInfo info = default;
        NativeInterop.SampleGetInfo(handle, &info);
        FrameCount = info.FrameCount;
        SampleRate = (int)info.SampleRate;
        Channels = (int)info.Channels;
        DurationSeconds = info.DurationSeconds;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_handle != 0)
        {
            NativeInterop.SampleDestroy(_handle);
            _handle = 0;
        }
    }
}
