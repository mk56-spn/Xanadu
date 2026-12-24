using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Xanadu.Audio;

internal static unsafe partial class NativeInterop
{
    private const string Lib = "xanadu_audio_native";

    static NativeInterop() =>
        NativeLibrary.SetDllImportResolver(typeof(NativeInterop).Assembly, ResolveNativeLibrary);

    /// <summary>Why the library doesn't load on this system (a glibc too old, a file missing), said once in the terminal; null when it does.</summary>
    public static string? Unloadable => _unloadable.Value;

    private static readonly Lazy<string?> _unloadable = new(() =>
    {
        if (ResolveNativeLibrary(Lib, typeof(NativeInterop).Assembly, null) != 0)
            return null;
        string why = "the file isn't there";
        try
        {
            if (File.Exists(Shipped))
                NativeLibrary.Load(Shipped);
        }
        catch (Exception refused) when (refused is DllNotFoundException or BadImageFormatException)
        {
            // .NET's first line is general advice; the loader's own reason is on the next.
            string[] lines = refused.Message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            why = lines[Math.Min(1, lines.Length - 1)];
        }
        Console.Error.WriteLine($"No sound: {Shipped} doesn't load: {why}");
        return why;
    });

    private static nint ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName != Lib)
            return 0;
        if (File.Exists(Shipped) && NativeLibrary.TryLoad(Shipped, out nint handle))
            return handle;

        return NativeLibrary.TryLoad(libraryName, assembly, searchPath, out nint fallback) ? fallback : 0;
    }

    /// <summary>Where the build puts the library for this system.</summary>
    private static string Shipped { get; } = ShippedPath();

    private static string ShippedPath()
    {

        string rid = OperatingSystem.IsWindows() ? "win-x64"
            : OperatingSystem.IsMacOS() ? (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "osx-arm64" : "osx-x64")
            : (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "linux-arm64" : "linux-x64");

        string fileName = OperatingSystem.IsWindows() ? $"{Lib}.dll"
            : OperatingSystem.IsMacOS() ? $"lib{Lib}.dylib"
            : $"lib{Lib}.so";

        return Path.Combine(AppContext.BaseDirectory, "runtimes", rid, "native", fileName);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XaEngineOptions
    {
        public int Backend;
        public int ShareMode;
        public uint SampleRate;
        public uint TargetPeriodMs;
        public int AllowFallback;
        public int EnableMasterLimiter;
        public byte* DeviceId;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XaDeviceInfo
    {
        public fixed byte Id[256];
        public fixed byte Name[256];
        public int IsDefault;
        public int Backend;
        public uint PreferredSampleRate;
        public uint Channels;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XaEngineInfo
    {
        public int ActiveBackend;
        public int ActiveShareMode;
        public uint SampleRate;
        public uint Channels;
        public uint PeriodFrames;
        public double BufferPeriodMs;
        public double OutputLatencyMs;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XaClockSnapshot
    {
        public double RawPositionSeconds;
        public double MixedPositionSeconds;
        public double HeardPositionSeconds;
        public double SmoothedPositionSeconds;
        public double OutputLatencySeconds;
        public double EffectiveRate;
        public ulong ChunkFrames;
        public long Chunks;
        public uint SampleRate;
        public int IsPlaying;
        public int IsPreRoll;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XaTapLevels
    {
        public float LeftPeak;
        public float RightPeak;
        public float Rms;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XaEvent
    {
        public int Type;
        public ulong TargetId;
        public int MarkerId;
        public double PositionSeconds;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XaPlayOptions
    {
        public float Volume;
        public float Pitch;
        public float Pan;
        public int CutGroup;
        public int Priority;
        public double DelaySeconds;
        public double DedupWindowMs;
        public ulong Id;
        public int Loop;
        public double FadeInSeconds;
        public ulong TrackId;
        public double TrackSeconds;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XaSampleInfo
    {
        public ulong FrameCount;
        public uint SampleRate;
        public uint Channels;
        public double DurationSeconds;
    }

    [LibraryImport(Lib, EntryPoint = "xa_enumerate_devices")]
    internal static partial int EnumerateDevices(int backend, XaDeviceInfo* outDevices, int maxDevices);

    [LibraryImport(Lib, EntryPoint = "xa_engine_create")]
    internal static partial nint EngineCreate(XaEngineOptions* options);

    [LibraryImport(Lib, EntryPoint = "xa_engine_destroy")]
    internal static partial void EngineDestroy(nint engine);

    [LibraryImport(Lib, EntryPoint = "xa_engine_get_info")]
    internal static partial void EngineGetInfo(nint engine, XaEngineInfo* outInfo);

    [LibraryImport(Lib, EntryPoint = "xa_engine_switch_device")]
    internal static partial int EngineSwitchDevice(nint engine, byte* deviceId, int shareMode);

    [LibraryImport(Lib, EntryPoint = "xa_engine_set_master_limiter")]
    internal static partial void EngineSetMasterLimiter(nint engine, int enabled);

    [LibraryImport(Lib, EntryPoint = "xa_engine_step")]
    internal static partial uint EngineStep(nint engine, uint frameCount, float* outInterleavedStereo);

    [LibraryImport(Lib, EntryPoint = "xa_engine_poll_event")]
    internal static partial int EnginePollEvent(nint engine, XaEvent* outEvent);

    [LibraryImport(Lib, EntryPoint = "xa_engine_get_master_bus")]
    internal static partial nint EngineGetMasterBus(nint engine);

    [LibraryImport(Lib, EntryPoint = "xa_bus_create")]
    internal static partial nint BusCreate(nint engine, byte* name, float volume, uint maxVoices);

    [LibraryImport(Lib, EntryPoint = "xa_bus_destroy")]
    internal static partial void BusDestroy(nint bus);

    [LibraryImport(Lib, EntryPoint = "xa_bus_set_volume")]
    internal static partial void BusSetVolume(nint bus, float volume, double durationSeconds, int easing);

    [LibraryImport(Lib, EntryPoint = "xa_bus_get_volume")]
    internal static partial float BusGetVolume(nint bus);

    [LibraryImport(Lib, EntryPoint = "xa_bus_set_pan")]
    internal static partial void BusSetPan(nint bus, float pan, double durationSeconds, int easing);

    [LibraryImport(Lib, EntryPoint = "xa_bus_get_pan")]
    internal static partial float BusGetPan(nint bus);

    [LibraryImport(Lib, EntryPoint = "xa_bus_set_muted")]
    internal static partial void BusSetMuted(nint bus, int muted);

    [LibraryImport(Lib, EntryPoint = "xa_bus_get_muted")]
    internal static partial int BusGetMuted(nint bus);

    [LibraryImport(Lib, EntryPoint = "xa_bus_set_max_voices")]
    internal static partial void BusSetMaxVoices(nint bus, uint maxVoices);

    [LibraryImport(Lib, EntryPoint = "xa_bus_get_max_voices")]
    internal static partial uint BusGetMaxVoices(nint bus);

    [LibraryImport(Lib, EntryPoint = "xa_bus_get_active_voices")]
    internal static partial uint BusGetActiveVoices(nint bus);

    [LibraryImport(Lib, EntryPoint = "xa_bus_set_filter")]
    internal static partial void BusSetFilter(nint bus, int filterType, float cutoffHz, float q, float gainDb, double durationSeconds, int easing);

    [LibraryImport(Lib, EntryPoint = "xa_bus_play_sample")]
    internal static partial void BusPlaySample(nint bus, nint sample, XaPlayOptions* options);

    [LibraryImport(Lib, EntryPoint = "xa_bus_set_duck")]
    internal static partial void BusSetDuck(nint bus, nint by, float gain, double attackSeconds, double holdSeconds, double releaseSeconds);

    [LibraryImport(Lib, EntryPoint = "xa_engine_set_voice")]
    internal static partial int EngineSetVoice(nint engine, ulong id, float volume, float pitch, float pan, double durationSeconds);

    [LibraryImport(Lib, EntryPoint = "xa_engine_stop_voice")]
    internal static partial void EngineStopVoice(nint engine, ulong id, double fadeSeconds);

    [LibraryImport(Lib, EntryPoint = "xa_bus_stop_all")]
    internal static partial void BusStopAll(nint bus);

    [LibraryImport(Lib, EntryPoint = "xa_bus_stop_cut_group")]
    internal static partial void BusStopCutGroup(nint bus, int cutGroup);

    [LibraryImport(Lib, EntryPoint = "xa_bus_get_tap_levels")]
    internal static partial void BusGetTapLevels(nint bus, XaTapLevels* outLevels);

    [LibraryImport(Lib, EntryPoint = "xa_bus_read_tap_mono")]
    internal static partial uint BusReadTapMono(nint bus, float* outSamples, uint count);

    [LibraryImport(Lib, EntryPoint = "xa_sample_load_file")]
    internal static partial nint SampleLoadFile(nint engine, byte* path);

    [LibraryImport(Lib, EntryPoint = "xa_sample_load_memory")]
    internal static partial nint SampleLoadMemory(nint engine, byte* data, nuint size);

    [LibraryImport(Lib, EntryPoint = "xa_sample_destroy")]
    internal static partial void SampleDestroy(nint sample);

    [LibraryImport(Lib, EntryPoint = "xa_sample_get_info")]
    internal static partial void SampleGetInfo(nint sample, XaSampleInfo* outInfo);

    [LibraryImport(Lib, EntryPoint = "xa_track_load_file")]
    internal static partial nint TrackLoadFile(nint engine, nint bus, byte* path);

    [LibraryImport(Lib, EntryPoint = "xa_track_load_memory")]
    internal static partial nint TrackLoadMemory(nint engine, nint bus, byte* data, nuint size);

    [LibraryImport(Lib, EntryPoint = "xa_track_destroy")]
    internal static partial void TrackDestroy(nint track);

    [LibraryImport(Lib, EntryPoint = "xa_track_get_id")]
    internal static partial ulong TrackGetId(nint track);

    [LibraryImport(Lib, EntryPoint = "xa_track_get_length_seconds")]
    internal static partial double TrackGetLengthSeconds(nint track);

    [LibraryImport(Lib, EntryPoint = "xa_track_play")]
    internal static partial void TrackPlay(nint track);

    [LibraryImport(Lib, EntryPoint = "xa_track_play_from")]
    internal static partial void TrackPlayFrom(nint track, double startSeconds);

    [LibraryImport(Lib, EntryPoint = "xa_track_pause")]
    internal static partial void TrackPause(nint track);

    [LibraryImport(Lib, EntryPoint = "xa_track_stop")]
    internal static partial void TrackStop(nint track);

    [LibraryImport(Lib, EntryPoint = "xa_track_seek")]
    internal static partial void TrackSeek(nint track, double seconds);

    [LibraryImport(Lib, EntryPoint = "xa_track_set_loop")]
    internal static partial void TrackSetLoop(nint track, double startSeconds, double endSeconds);

    [LibraryImport(Lib, EntryPoint = "xa_track_clear_loop")]
    internal static partial void TrackClearLoop(nint track);

    [LibraryImport(Lib, EntryPoint = "xa_track_set_volume")]
    internal static partial void TrackSetVolume(nint track, float volume, double durationSeconds, int easing);

    [LibraryImport(Lib, EntryPoint = "xa_track_drop_waiting")]
    internal static partial void TrackDropWaiting(nint track);

    [LibraryImport(Lib, EntryPoint = "xa_track_fade_out")]
    internal static partial void TrackFadeOut(nint track, double seconds);

    [LibraryImport(Lib, EntryPoint = "xa_track_get_volume")]
    internal static partial float TrackGetVolume(nint track);

    [LibraryImport(Lib, EntryPoint = "xa_track_set_pan")]
    internal static partial void TrackSetPan(nint track, float pan, double durationSeconds, int easing);

    [LibraryImport(Lib, EntryPoint = "xa_track_get_pan")]
    internal static partial float TrackGetPan(nint track);

    [LibraryImport(Lib, EntryPoint = "xa_track_set_rate")]
    internal static partial void TrackSetRate(nint track, double rate, double durationSeconds, int easing);

    [LibraryImport(Lib, EntryPoint = "xa_track_get_rate")]
    internal static partial double TrackGetRate(nint track);

    [LibraryImport(Lib, EntryPoint = "xa_track_set_tempo")]
    internal static partial void TrackSetTempo(nint track, double tempo);

    [LibraryImport(Lib, EntryPoint = "xa_track_get_tempo")]
    internal static partial double TrackGetTempo(nint track);

    [LibraryImport(Lib, EntryPoint = "xa_track_set_semitones")]
    internal static partial void TrackSetSemitones(nint track, double semitones);

    [LibraryImport(Lib, EntryPoint = "xa_track_get_semitones")]
    internal static partial double TrackGetSemitones(nint track);

    [LibraryImport(Lib, EntryPoint = "xa_track_set_filter")]
    internal static partial void TrackSetFilter(nint track, int filterType, float cutoffHz, float q, float gainDb, double durationSeconds, int easing);

    [LibraryImport(Lib, EntryPoint = "xa_track_add_marker")]
    internal static partial int TrackAddMarker(nint track, double positionSeconds);

    [LibraryImport(Lib, EntryPoint = "xa_track_clear_markers")]
    internal static partial void TrackClearMarkers(nint track);

    [LibraryImport(Lib, EntryPoint = "xa_track_get_clock")]
    internal static partial void TrackGetClock(nint track, XaClockSnapshot* outClock);

    [LibraryImport(Lib, EntryPoint = "xa_track_get_tap_levels")]
    internal static partial void TrackGetTapLevels(nint track, XaTapLevels* outLevels);

    [LibraryImport(Lib, EntryPoint = "xa_track_read_tap_mono")]
    internal static partial uint TrackReadTapMono(nint track, float* outSamples, uint count);

    [LibraryImport(Lib, EntryPoint = "xa_decoder_open_file")]
    internal static partial nint DecoderOpenFile(byte* path, uint targetSampleRate, uint targetChannels);

    [LibraryImport(Lib, EntryPoint = "xa_decoder_open_memory")]
    internal static partial nint DecoderOpenMemory(byte* data, nuint size, uint targetSampleRate, uint targetChannels);

    [LibraryImport(Lib, EntryPoint = "xa_decoder_destroy")]
    internal static partial void DecoderDestroy(nint decoder);

    [LibraryImport(Lib, EntryPoint = "xa_decoder_get_length_frames")]
    internal static partial ulong DecoderGetLengthFrames(nint decoder);

    [LibraryImport(Lib, EntryPoint = "xa_decoder_get_sample_rate")]
    internal static partial uint DecoderGetSampleRate(nint decoder);

    [LibraryImport(Lib, EntryPoint = "xa_decoder_get_channels")]
    internal static partial uint DecoderGetChannels(nint decoder);

    [LibraryImport(Lib, EntryPoint = "xa_decoder_read_frames")]
    internal static partial ulong DecoderReadFrames(nint decoder, float* outBuffer, ulong frameCount);
}
