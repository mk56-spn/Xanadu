using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Xanadu.Spine.Device;

/// <summary>
/// The card's clocks and power while frames run, from NVIDIA's management library: a GPU time means
/// nothing without the clock it ran at, and a light load runs far below the top one.
/// <see cref="GpuTimes"/> samples it as it polls, and prints each group's thousands of cycles from the
/// mean. Silent on other cards.
/// </summary>
internal static unsafe class GpuClocks
{
    private const string LibraryName = "libnvidia-ml.so.1";
    private const int GraphicsClock = 0, MemoryClock = 2, EveryMs = 20;

    private static delegate* unmanaged<nint, int, uint*, int> _clock;
    private static delegate* unmanaged<nint, int, uint*, int> _maxClock;
    private static delegate* unmanaged<nint, uint*, int> _power;
    private static delegate* unmanaged<nint, int*, int> _state;
    private static delegate* unmanaged<nint, ulong*, int> _slowed;
    private static nint _device;
    private static volatile bool _ready;
    private static readonly System.Threading.Lock Opening = new();
    private static bool _started, _opened;
    private static long _next;
    private static int _samples, _lowestState, _highestState;
    private static double _sum, _memory, _watts;
    private static uint _least, _most, _top;
    private static ulong _reasons;

    /// <summary>The mean graphics clock in MHz since the last <see cref="Take"/>, 0 with no samples.</summary>
    public static double MeanMHz => _samples == 0 ? 0 : _sum / _samples;

    /// <summary>One sample, at most every 20 ms.</summary>
    public static void Sample()
    {
        if (!_ready)
        {
            if (!_started)
            {
                _started = true;
                System.Threading.Tasks.Task.Run(Open);
            }
            return;
        }
        long now = Environment.TickCount64;
        if (_device == 0 || now < _next)
            return;
        _next = now + EveryMs;

        uint clock, memory, milliwatts;
        int state;
        ulong reasons;
        if (_clock(_device, GraphicsClock, &clock) != 0)
            return;
        _clock(_device, MemoryClock, &memory);
        _power(_device, &milliwatts);
        _state(_device, &state);
        _slowed(_device, &reasons);
        if (_samples == 0)
            (_least, _most, _lowestState, _highestState) = (clock, clock, state, state);
        _samples++;
        _sum += clock;
        _memory += memory;
        _watts += milliwatts / 1000.0;
        _least = Math.Min(_least, clock);
        _most = Math.Max(_most, clock);
        _lowestState = Math.Min(_lowestState, state);
        _highestState = Math.Max(_highestState, state);
        _reasons |= reasons;
    }

    /// <summary>The card's performance state now, 0 the fastest; -1 when it isn't known.</summary>
    public static int State()
    {
        Open();
        int state;
        return _ready && _state(_device, &state) == 0 ? state : -1;
    }

    /// <summary>One line about the samples since the last call ("" with none), which it then forgets.</summary>
    public static string Take()
    {
        if (_samples == 0)
            return "";
        string states = _lowestState == _highestState ? $"P{_lowestState}" : $"P{_lowestState}-P{_highestState}";
        string line = $"GPU clock: {_sum / _samples:0} MHz mean ({_least}-{_most}, card's top {_top}), memory {_memory / _samples:0} MHz, "
            + $"{states}, {_watts / _samples:0.#} W, {_samples} samples{Reasons(_reasons)}";
        (_samples, _sum, _memory, _watts, _reasons) = (0, 0, 0, 0, 0);
        return line;
    }

    // NVML's "clocks event reasons" bits: why the clock was below the top.
    private static string Reasons(ulong bits)
    {
        List<string> why = [];
        ReadOnlySpan<(ulong Bit, string Name)> known =
        [
            (0x1, "idle"), (0x2, "app setting"), (0x4, "power cap"), (0x8, "hardware slowdown"), (0x10, "sync boost"),
            (0x20, "software thermal"), (0x40, "hardware thermal"), (0x80, "power brake"), (0x100, "display setting"),
        ];
        foreach ((ulong bit, string name) in known)
            if ((bits & bit) != 0)
                why.Add(name);
        return why.Count == 0 ? "" : ", held back by: " + string.Join(", ", why);
    }

    private static void Open()
    {
        lock (Opening)
        {
            if (!_opened)
                OpenLibrary();
            _opened = true;
        }
    }

    private static void OpenLibrary()
    {
        if (!NativeLibrary.TryLoad(LibraryName, out nint library))
            return;
        var init = (delegate* unmanaged<int>)NativeLibrary.GetExport(library, "nvmlInit_v2");
        var first = (delegate* unmanaged<uint, nint*, int>)NativeLibrary.GetExport(library, "nvmlDeviceGetHandleByIndex_v2");
        _clock = (delegate* unmanaged<nint, int, uint*, int>)NativeLibrary.GetExport(library, "nvmlDeviceGetClockInfo");
        _maxClock = (delegate* unmanaged<nint, int, uint*, int>)NativeLibrary.GetExport(library, "nvmlDeviceGetMaxClockInfo");
        _power = (delegate* unmanaged<nint, uint*, int>)NativeLibrary.GetExport(library, "nvmlDeviceGetPowerUsage");
        _state = (delegate* unmanaged<nint, int*, int>)NativeLibrary.GetExport(library, "nvmlDeviceGetPerformanceState");
        _slowed = (delegate* unmanaged<nint, ulong*, int>)NativeLibrary.GetExport(library, "nvmlDeviceGetCurrentClocksThrottleReasons");
        nint device;
        uint top;
        if (init() != 0 || first(0, &device) != 0)
            return;
        _maxClock(device, GraphicsClock, &top);
        (_device, _top) = (device, top);
        _ready = true;
    }
}
