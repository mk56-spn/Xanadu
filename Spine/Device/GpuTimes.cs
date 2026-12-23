using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using MoonWorks.Graphics;

namespace Xanadu.Spine.Device;

/// <summary>
/// GPU time per debug group, measured on the GPU by our Vulkan layer
/// (HostCore/Native/gpu_times_layer.c): SDL_GPU has no timestamp queries, so
/// the layer puts them around every <see cref="GpuScopes.Scope"/> and every
/// command buffer. On whenever the layer is built (gcc and
/// External/fetch-vulkan-headers.sh); <c>XANADU_GPU_TIMES=0</c> turns it off,
/// <c>=1</c> also prints a tree of milliseconds per frame once a second, under the clock they ran at (<see cref="GpuClocks"/>), with each group's fragment and compute shader invocations. Each
/// frame's groups go to <see cref="FrameTimed"/> (the frame autopsy recorder).
/// </summary>
/// <remarks>
/// A group's time runs from when the GPU finished everything before it to when
/// it finished its own work, so children add up to their parent and nothing is
/// counted twice. Work SDL overlaps across groups lands in the later one.
/// </remarks>
public static unsafe class GpuTimes
{
    private const string LayerName = "VK_LAYER_XANADU_gpu_times";
    private const string LayerFile = "libxanadu_gpu_times.so";
    private const string FramePrefix = "frame ";

    [StructLayout(LayoutKind.Sequential)]
    private struct Range
    {
        public fixed byte Name[56];
        public int Depth;
        public int Index;
        public ulong Serial;
        public double StartNs;
        public double DurationNs;
        public ulong Fragments;
        public ulong Threads;
        public int Counted;
    }

    private sealed class Total
    {
        public double Ns, Fragments, Threads;
        public int Count, CountedFrames;
        public int Depth;
    }

    private static delegate* unmanaged<Range*, int, int> _read;
    private static delegate* unmanaged<int> _active;
    private static delegate* unmanaged<int, void> _count;
    private static readonly Dictionary<string, Total> Totals = [];
    private static readonly List<string> Order = [];
    private static readonly string[] Names = new string[32];
    private static readonly Range[] Buffer = new Range[4096];
    private static int _frames;
    private static double _otherNs;
    private static int _otherCount;
    private static long _lastPrint = Environment.TickCount64;
    private static bool _warned, _print;
    private static readonly List<(int Depth, string Name, double Ms)> FrameRanges = [];
    private static readonly GpuFrameParts Parts = new();

    /// <summary>One debug group's timing and (on counted frames) fragment/compute invocation counts.</summary>
    public readonly record struct GpuRangeSample(int Depth, string Name, double Ms, ulong Fragments, ulong Threads, bool Counted);

    /// <summary>One frame's groups once the GPU has run them: the frame number from its "frame N" group, then each group (depth 1 is the frame) in recording order.</summary>
    public delegate void FrameHandler(long number, ReadOnlySpan<(int Depth, string Name, double Ms)> ranges);

    /// <summary>Per-frame callback with both timings and invocation counts, for the shader IDE.</summary>
    public delegate void SampleHandler(long number, ReadOnlySpan<GpuRangeSample> ranges);

    public static FrameHandler? FrameTimed { get; set; }

    public static SampleHandler? FrameSampled { get; set; }

    /// <summary>Mean GPU clock in MHz over recent polls (0 when unavailable).</summary>
    public static double MeanMHz => GpuClocks.MeanMHz;

    /// <summary>Short path for a stack's GPU scope name (strips <c>Assets/Shaders/</c>).</summary>
    public static string ShortPath(string path) =>
        path.StartsWith("Assets/Shaders/", StringComparison.Ordinal) ? path["Assets/Shaders/".Length..] : path;

    /// <summary>Debug-group name wrapping a stack's graph passes.</summary>
    public static string StackScope(string path) => "stack " + ShortPath(path);

    /// <summary>The name of a frame's outer group; <see cref="FrameTimed"/> gets the number back.</summary>
    public static string FrameName(long number) => FramePrefix + number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>True once the layer is loaded; debug groups are only recorded then.</summary>
    public static bool Enabled { get; private set; }

    /// <summary>
    /// Whether every scope is timed (the default) or only whole ones: the frame and each stack, opened with
    /// <c>whole: true</c>. Off, a stack runs as it would in the game, with one pair of timestamps around it instead of a
    /// pair per pass and no invocation counting, so its total is what it really costs. The shader IDE's PER PASS switch.
    /// </summary>
    public static bool PerPass
    {
        get => _perPass;
        set
        {
            _perPass = value;
            if (Enabled)
                _count(value ? 1 : 0);
        }
    }

    private static bool _perPass = true;

    /// <summary>The groups open on this thread, the outermost first: what a <see cref="Part"/> goes on in.</summary>
    [ThreadStatic] private static List<string>? _open;
    internal static List<string> Open => _open ??= [];

    /// <summary>
    /// Goes on, in a command buffer of its own (<paramref name="commands"/>), in the groups open now: what it records is
    /// timed inside them, as if it were still the frame's buffer (<see cref="GpuFrameParts"/>). Dispose it before the submit.
    /// </summary>
    public static GpuPart Part(CommandBuffer commands) => new(commands);

    /// <summary>The last report printed, for an overlay to show.</summary>
    public static string Report { get; private set; } = "";

    /// <summary>Puts the layer in Vulkan's chain. Must run before the graphics device is made.</summary>
    public static void Install()
    {
        string? setting = Environment.GetEnvironmentVariable("XANADU_GPU_TIMES");
        if (setting == "0" || !OperatingSystem.IsLinux())
            return;
        _print = setting == "1";
        // XANADU_GPU_PER_PASS=0: only whole scopes (frame, stacks, the Spine world), so a total isn't inflated by a
        // pair of timestamps a pass.
        _perPass = Environment.GetEnvironmentVariable("XANADU_GPU_PER_PASS") != "0";

        string folder = AppContext.BaseDirectory.TrimEnd('/');
        string library = Path.Combine(folder, LayerFile);
        if (!File.Exists(library))
        {
            if (_print)
                Console.WriteLine($"GPU times: {LayerFile} isn't built; run External/fetch-vulkan-headers.sh and rebuild");
            return;
        }

        VulkanLayerChain.Add(LayerName, folder);

        // The loader opens the same file, so this handle reaches the layer's own ring.
        nint handle = NativeLibrary.Load(library);
        _read = (delegate* unmanaged<Range*, int, int>)NativeLibrary.GetExport(handle, "xgt_read");
        _active = (delegate* unmanaged<int>)NativeLibrary.GetExport(handle, "xgt_active");
        _count = (delegate* unmanaged<int, void>)NativeLibrary.GetExport(handle, "xgt_count");
        Enabled = true;
    }

    /// <summary>Drains finished ranges and prints the averages once a second (and when <paramref name="now"/> is set).</summary>
    public static void Poll(bool now = false)
    {
        if (!Enabled)
            return;
        if (_print || FrameSampled is not null)
            GpuClocks.Sample();

        if (_active() == 0)
        {
            if (!_warned)
                Console.WriteLine("GPU times: the layer isn't in the device chain (is the Vulkan loader older than 1.3.234?)");
            _warned = true;
            return;
        }

        int count;
        fixed (Range* buffer = Buffer)
        {
            while ((count = _read(buffer, Buffer.Length)) > 0)
                Add(buffer, count);
        }

        if (!_print || (!now && Environment.TickCount64 - _lastPrint < 1000))
            return;
        _lastPrint = Environment.TickCount64;
        if (_frames == 0)
            return;

        Print();
        Totals.Clear();
        Order.Clear();
        _frames = 0;
        _otherNs = 0;
        _otherCount = 0;
    }

    private static void Add(Range* ranges, int count)
    {
        // Ranges arrive grouped by command buffer, in recording order with depths.
        int start = 0;
        while (start < count)
        {
            int end = start;
            while (end < count && ranges[end].Serial == ranges[start].Serial)
                end++;
            AddCommandBuffer(ranges, start, end);
            start = end;
        }
    }

    private static void AddCommandBuffer(Range* ranges, int start, int end)
    {
        long number = -1;
        for (int i = start; i < end && number < 0; i++)
        {
            if (ranges[i].Depth == 1 && Name(ref ranges[i]).TrimStart(GpuFrameParts.Mark) is var name && name.StartsWith(FramePrefix, StringComparison.Ordinal))
                number = long.TryParse(name.AsSpan(FramePrefix.Length), out long parsed) ? parsed : -1;
        }

        if (number < 0)
        {
            // Uploads, screenshots and the like: one line for all of them.
            for (int i = start; i < end; i++)
            {
                if (ranges[i].Depth == 0)
                {
                    _otherNs += ranges[i].DurationNs;
                    _otherCount++;
                }
            }
            return;
        }

        List<GpuRangeSample> samples = [];
        for (int i = start; i < end; i++)
        {
            ref Range range = ref ranges[i];
            if (range.Depth > 0)
                samples.Add(new GpuRangeSample(Math.Min(range.Depth, Names.Length - 1), Name(ref range), range.DurationNs / 1e6, range.Fragments, range.Threads, range.Counted != 0));
        }
        Parts.Add(number, samples);
        while (Parts.TryTake(out long whole, out List<GpuRangeSample> frame))
            AddFrame(whole, frame);
    }

    private static void AddFrame(long number, List<GpuRangeSample> samples)
    {
        // A frame that counted invocations ran slower for it: its counts are kept, its times aren't.
        bool counted = samples.Exists(sample => sample.Counted);
        if (!counted)
            _frames++;
        FrameRanges.Clear();
        for (int i = 0; i < samples.Count; i++)
        {
            GpuRangeSample sample = samples[i];
            int depth = sample.Depth;
            if (depth == 1)
            {
                samples[i] = sample = sample with { Name = "frame" };
                GpuWake.Frame(sample.Ms);
            }
            Names[depth] = sample.Name;
            FrameRanges.Add((depth, sample.Name, sample.Ms));
            string key = string.Join(" / ", Names, 1, depth);
            if (!Totals.TryGetValue(key, out Total? total))
            {
                total = new Total { Depth = depth - 1 };
                Totals[key] = total;
                Order.Add(key);
            }
            if (sample.Counted)
            {
                total.Fragments += sample.Fragments;
                total.Threads += sample.Threads;
                total.CountedFrames++;
            }
            if (counted)
                continue;

            total.Ns += sample.Ms * 1e6;
            total.Count++;
        }

        if (!counted)
            FrameTimed?.Invoke(number, CollectionsMarshal.AsSpan(FrameRanges));
        FrameSampled?.Invoke(number, CollectionsMarshal.AsSpan(samples));
    }

    private static string Name(ref Range range)
    {
        fixed (byte* name = range.Name)
            return Marshal.PtrToStringUTF8((nint)name) ?? "?";
    }

    private static string Ran(double invocations, string unit) =>
        invocations < 1 ? "" : invocations < 10_000 ? $"  {invocations:0} {unit}" : $"  {invocations / 1000:0}k {unit}";

    private static void Print()
    {
        var text = new StringBuilder();
        double mhz = GpuClocks.MeanMHz;
        if (GpuClocks.Take() is { Length: > 0 } clocks)
            text.AppendLine(clocks);
        text.AppendLine($"GPU times: ms per frame, mean of {_frames} frames{(mhz > 0 ? "; thousands of GPU cycles at the mean clock" : "")}");
        foreach (string key in Order)
        {
            Total total = Totals[key];
            string name = new string(' ', total.Depth * 2) + key[(key.LastIndexOf(" / ", StringComparison.Ordinal) is var cut and >= 0 ? cut + 3 : 0)..];
            double ms = total.Ns / 1e6 / _frames;
            double calls = (double)total.Count / _frames;
            string each = calls > 1.01 ? $"  ×{calls:0.#}" : "";
            string cycles = mhz > 0 ? $" {ms * mhz,8:0.0}k" : "";
            // Per call, then times the calls: a group can open several times a frame.
            double perCount = total.CountedFrames == 0 ? 0 : calls / total.CountedFrames;
            string ran = Ran(total.Fragments * perCount, "frag") + Ran(total.Threads * perCount, "thread");
            text.AppendLine($"  {name,-44} {ms,8:0.000}{cycles}{ran}{each}");
        }
        if (_otherCount > 0)
            text.AppendLine($"  {"other command buffers",-44} {_otherNs / 1e6 / _frames,8:0.000}  ×{(double)_otherCount / _frames:0.#}");
        GpuLaps.Print(text);
        Report = text.ToString();
        Console.Write(Report);
    }
}

/// <summary>A named stretch of GPU work, timed by <see cref="GpuTimes"/>. Free when timing is off.</summary>
public readonly ref struct GpuScope
{
    private readonly CommandBuffer? _commands;

    public GpuScope(CommandBuffer commands, string name, bool whole)
    {
        if (!GpuTimes.Enabled || !(whole || GpuTimes.PerPass))
            return;
        _commands = commands;
        commands.PushDebugGroup(name);
        GpuTimes.Open.Add(name);
    }

    public void Dispose()
    {
        if (_commands is null)
            return;
        _commands.PopDebugGroup();
        GpuTimes.Open.RemoveAt(GpuTimes.Open.Count - 1);
    }
}

/// <summary>See <see cref="GpuTimes.Part"/>.</summary>
public readonly ref struct GpuPart
{
    private readonly CommandBuffer _commands;
    private readonly int _groups;

    public GpuPart(CommandBuffer commands)
    {
        (_commands, _groups) = (commands, GpuTimes.Open.Count);
        foreach (string name in GpuTimes.Open)
            commands.PushDebugGroup(GpuFrameParts.Mark + name);
    }

    public void Dispose()
    {
        for (int i = 0; i < _groups; i++)
            _commands.PopDebugGroup();
    }
}

public static class GpuScopes
{
    /// <summary>
    /// <c>using var _ = commands.Scope("bloom");</c> times everything recorded until the scope ends. Open and close it on
    /// the same side of a render pass's begin and end. A <paramref name="whole"/> scope (a frame, a stack) stays timed
    /// when <see cref="GpuTimes.PerPass"/> is off.
    /// </summary>
    public static GpuScope Scope(this CommandBuffer commands, string name, bool whole = false) => new(commands, name, whole);
}
