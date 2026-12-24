using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Xanadu.Audio;

/// <summary>
/// Unified, standalone rhythm-game audio engine backed by the native C++ miniaudio + Signalsmith Stretch shim.
/// Owns a single OS audio device (or deterministic <see cref="AudioBackend.Null"/> device), mixer buses,
/// shared PCM samples, high-polyphony voice pools, and sample-accurate tracks.
/// </summary>
public sealed unsafe class AudioEngine : IDisposable
{
    private nint _handle;
    private readonly IAudioLogger _logger;
    private readonly ConcurrentDictionary<ulong, WeakReference<AudioTrack>> _tracks = new();
    private bool _disposed;

    public AudioBus MasterBus { get; }
    public AudioBackend ActiveBackend { get; private set; }
    public AudioShareMode ActiveShareMode { get; private set; }
    public int SampleRate { get; private set; }
    public int Channels { get; private set; }
    public int PeriodFrames { get; private set; }
    public double BufferPeriodMs { get; private set; }
    public double OutputLatencyMs { get; private set; }

    public event Action? OnDeviceChanged;
    public event Action? OnDeviceLost;

    private AudioEngine(nint handle, IAudioLogger logger)
    {
        _handle = handle;
        _logger = logger;
        RefreshInfo();
        MasterBus = new AudioBus(this, NativeInterop.EngineGetMasterBus(handle), "Master", isMaster: true);
    }

    /// <summary>Enumerates available OS playback devices for the requested backend.</summary>
    public static IReadOnlyList<AudioDeviceInfo> GetDevices(AudioBackend backend = AudioBackend.Auto)
    {
        const int maxDevices = 64;
        var buffer = new NativeInterop.XaDeviceInfo[maxDevices];
        int count;
        fixed (NativeInterop.XaDeviceInfo* ptr = buffer)
            count = NativeInterop.EnumerateDevices((int)backend, ptr, maxDevices);

        var result = new List<AudioDeviceInfo>(count);
        for (int i = 0; i < count; i++)
        {
            fixed (NativeInterop.XaDeviceInfo* item = &buffer[i])
            {
                string id = Marshal.PtrToStringUTF8((nint)item->Id) ?? string.Empty;
                string name = Marshal.PtrToStringUTF8((nint)item->Name) ?? string.Empty;
                result.Add(new AudioDeviceInfo(
                    id,
                    name,
                    item->IsDefault != 0,
                    (AudioBackend)item->Backend,
                    (int)item->PreferredSampleRate,
                    (int)item->Channels));
            }
        }

        return result;
    }

    /// <summary>Creates a new <see cref="AudioEngine"/> instance.</summary>
    /// <exception cref="InvalidOperationException">No device opens, or the native library doesn't load here: play on without sound.</exception>
    public static AudioEngine Create(AudioEngineOptions? options = null)
    {
        options ??= new AudioEngineOptions();
        IAudioLogger logger = options.Logger ?? NullAudioLogger.Instance;
        if (NativeInterop.Unloadable is { } why)
            throw new InvalidOperationException($"The audio library doesn't load: {why}");

        byte[]? deviceBytes = string.IsNullOrEmpty(options.DeviceId)
            ? null
            : Encoding.UTF8.GetBytes(options.DeviceId + '\0');

        nint handle;
        fixed (byte* devPtr = deviceBytes)
        {
            var nativeOpts = new NativeInterop.XaEngineOptions
            {
                Backend = (int)options.Backend,
                ShareMode = (int)options.ShareMode,
                SampleRate = (uint)Math.Max(0, options.SampleRate),
                TargetPeriodMs = (uint)Math.Max(0, options.TargetPeriodMs),
                AllowFallback = options.AllowFallback ? 1 : 0,
                EnableMasterLimiter = options.EnableMasterLimiter ? 1 : 0,
                DeviceId = devPtr,
            };
            handle = NativeInterop.EngineCreate(&nativeOpts);
        }

        if (handle == 0)
        {
            logger.Error($"Failed to initialize AudioEngine (backend={options.Backend}, shareMode={options.ShareMode}).");
            throw new InvalidOperationException($"Failed to initialize AudioEngine (backend={options.Backend}).");
        }

        return new AudioEngine(handle, logger);
    }

    /// <summary>Enables or disables the master zero-latency soft-limiter.</summary>
    public void SetMasterLimiter(bool enabled)
    {
        ThrowIfDisposed();
        NativeInterop.EngineSetMasterLimiter(_handle, enabled ? 1 : 0);
    }

    /// <summary>Switches output to another playback device (or default if <paramref name="deviceId"/> is null/empty).</summary>
    public bool SwitchDevice(string? deviceId, AudioShareMode shareMode = AudioShareMode.LowLatency)
    {
        ThrowIfDisposed();
        byte[]? bytes = string.IsNullOrEmpty(deviceId) ? null : Encoding.UTF8.GetBytes(deviceId + '\0');
        int ok;
        fixed (byte* ptr = bytes)
            ok = NativeInterop.EngineSwitchDevice(_handle, ptr, (int)shareMode);

        if (ok != 0)
            RefreshInfo();
        return ok != 0;
    }

    /// <summary>Creates a mixing bus routed into <see cref="MasterBus"/>.</summary>
    public AudioBus CreateBus(string name, float volume = 1f, int maxVoices = 64)
    {
        ThrowIfDisposed();
        byte[] nameBytes = Encoding.UTF8.GetBytes(name + '\0');
        nint busHandle;
        fixed (byte* ptr = nameBytes)
            busHandle = NativeInterop.BusCreate(_handle, ptr, volume, (uint)Math.Max(1, maxVoices));

        if (busHandle == 0)
            throw new InvalidOperationException($"Failed to create audio bus '{name}'.");

        return new AudioBus(this, busHandle, name, isMaster: false);
    }

    /// <summary>Loads and decodes an immutable shared PCM <see cref="AudioSample"/> from disk.</summary>
    public AudioSample? LoadSample(string filePath)
    {
        ThrowIfDisposed();
        byte[] pathBytes = Encoding.UTF8.GetBytes(filePath + '\0');
        nint handle;
        fixed (byte* ptr = pathBytes)
            handle = NativeInterop.SampleLoadFile(_handle, ptr);

        if (handle == 0)
        {
            _logger.Error($"Failed to load audio sample '{filePath}'.");
            return null;
        }

        return new AudioSample(handle);
    }

    /// <summary>Loads and decodes an immutable shared PCM <see cref="AudioSample"/> from memory (no temp files).</summary>
    public AudioSample? LoadSample(ReadOnlySpan<byte> data)
    {
        ThrowIfDisposed();
        if (data.IsEmpty)
            return null;

        nint handle;
        fixed (byte* ptr = data)
            handle = NativeInterop.SampleLoadMemory(_handle, ptr, (nuint)data.Length);

        if (handle == 0)
        {
            _logger.Error("Failed to decode audio sample from memory.");
            return null;
        }

        return new AudioSample(handle);
    }

    /// <summary>Takes the voices played as <paramref name="id"/> to this volume, pitch and pan in <paramref name="seconds"/>; false when there are none any more.</summary>
    public bool SetVoice(ulong id, float volume, float pitch, float pan, double seconds) =>
        !_disposed && NativeInterop.EngineSetVoice(_handle, id, volume, pitch, pan, seconds) != 0;

    /// <summary>Fades the voices played as <paramref name="id"/> out and ends them; one that hasn't begun never does.</summary>
    public void StopVoice(ulong id, double fadeSeconds = 0.003)
    {
        if (!_disposed)
            NativeInterop.EngineStopVoice(_handle, id, fadeSeconds);
    }

    /// <summary>Loads and decodes an immutable shared PCM <see cref="AudioSample"/> from a <see cref="Stream"/>.</summary>
    public AudioSample? LoadSample(Stream stream) => LoadSample(ReadAllBytes(stream));

    /// <summary>Opens a streaming <see cref="AudioTrack"/> from disk routed to <paramref name="bus"/> (or Master).</summary>
    public AudioTrack? LoadTrack(string filePath, AudioBus? bus = null)
    {
        ThrowIfDisposed();
        byte[] pathBytes = Encoding.UTF8.GetBytes(filePath + '\0');
        nint busHandle = bus is not null ? bus.Handle : MasterBus.Handle;
        nint handle;
        fixed (byte* ptr = pathBytes)
            handle = NativeInterop.TrackLoadFile(_handle, busHandle, ptr);

        if (handle == 0)
        {
            _logger.Error($"Failed to load audio track '{filePath}'.");
            return null;
        }

        return RegisterTrack(handle);
    }

    /// <summary>Opens an in-memory <see cref="AudioTrack"/> from bytes (e.g. extracted from a .osz/.zip archive).</summary>
    public AudioTrack? LoadTrack(ReadOnlySpan<byte> data, AudioBus? bus = null, AudioFormat format = AudioFormat.Auto)
    {
        _ = format;
        ThrowIfDisposed();
        if (data.IsEmpty)
            return null;

        nint busHandle = bus is not null ? bus.Handle : MasterBus.Handle;
        nint handle;
        fixed (byte* ptr = data)
            handle = NativeInterop.TrackLoadMemory(_handle, busHandle, ptr, (nuint)data.Length);

        if (handle == 0)
        {
            _logger.Error("Failed to load audio track from memory.");
            return null;
        }

        return RegisterTrack(handle);
    }

    /// <summary>Opens an in-memory <see cref="AudioTrack"/> from a <see cref="Stream"/> (no temp files).</summary>
    public AudioTrack? LoadTrack(Stream stream, AudioFormat format = AudioFormat.Auto, AudioBus? bus = null) =>
        LoadTrack(ReadAllBytes(stream), bus, format);

    /// <summary>
    /// Deterministically advances the mixer by <paramref name="frameCount"/> frames (intended for <see cref="AudioBackend.Null"/>).
    /// Optionally writes mixed interleaved stereo samples to <paramref name="outputStereo"/>.
    /// </summary>
    public int Step(int frameCount, Span<float> outputStereo = default)
    {
        ThrowIfDisposed();
        if (frameCount <= 0)
            return 0;

        if (outputStereo.IsEmpty)
            return (int)NativeInterop.EngineStep(_handle, (uint)frameCount, null);

        int frames = Math.Min(frameCount, outputStereo.Length / 2);
        fixed (float* ptr = outputStereo)
            return (int)NativeInterop.EngineStep(_handle, (uint)frames, ptr);
    }

    /// <summary>Drains lock-free events from the audio thread and dispatches track/device callbacks.</summary>
    public int PollEvents()
    {
        ThrowIfDisposed();
        int dispatched = 0;
        NativeInterop.XaEvent nativeEvent = default;
        while (NativeInterop.EnginePollEvent(_handle, &nativeEvent) != 0)
        {
            dispatched++;
            var ev = new AudioEvent(
                (AudioEventType)nativeEvent.Type,
                nativeEvent.TargetId,
                nativeEvent.MarkerId,
                nativeEvent.PositionSeconds);

            switch (ev.Type)
            {
                case AudioEventType.DeviceChanged:
                    RefreshInfo();
                    OnDeviceChanged?.Invoke();
                    break;
                case AudioEventType.DeviceLost:
                    OnDeviceLost?.Invoke();
                    break;
                case AudioEventType.TrackEnded:
                case AudioEventType.TrackLooped:
                case AudioEventType.TrackMarker:
                    if (_tracks.TryGetValue(ev.TrackId, out WeakReference<AudioTrack>? weak) &&
                        weak.TryGetTarget(out AudioTrack? track))
                    {
                        track.DispatchEvent(ev);
                    }
                    break;
            }
        }

        return dispatched;
    }

    internal void UnregisterTrack(ulong trackId) => _tracks.TryRemove(trackId, out _);

    private AudioTrack RegisterTrack(nint handle)
    {
        var track = new AudioTrack(this, handle);
        _tracks[track.Id] = new WeakReference<AudioTrack>(track);
        return track;
    }

    private void RefreshInfo()
    {
        NativeInterop.XaEngineInfo info = default;
        NativeInterop.EngineGetInfo(_handle, &info);
        ActiveBackend = (AudioBackend)info.ActiveBackend;
        ActiveShareMode = (AudioShareMode)info.ActiveShareMode;
        SampleRate = (int)info.SampleRate;
        Channels = (int)info.Channels;
        PeriodFrames = (int)info.PeriodFrames;
        BufferPeriodMs = info.BufferPeriodMs;
        OutputLatencyMs = info.OutputLatencyMs;
    }

    private static byte[] ReadAllBytes(Stream stream)
    {
        if (stream is MemoryStream ms && ms.TryGetBuffer(out ArraySegment<byte> seg))
            return [.. seg];

        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _tracks.Clear();
        if (_handle != 0)
        {
            NativeInterop.EngineDestroy(_handle);
            _handle = 0;
        }
    }
}
