using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace Xanadu.Core.Diagnostics;

/// <summary>One timed stretch of a launch: what, on which thread, from and to (ms since the process started).</summary>
public readonly record struct LaunchSpan(string Name, int Thread, string ThreadName, double StartMs, double EndMs)
{
    public double Ms => EndMs - StartMs;
}

/// <summary>
/// Everything a launch does before it is usable, timed: from the process starting (and, through <c>run.sh</c>, from
/// <c>dotnet run</c> being typed) to the first frame, then on until loading settles (no span open or ended for
/// <see cref="SettleFrames"/> frames). Spans nest by time on their thread; the DevTools LAUNCH view draws the tree.
/// </summary>
public static class LaunchTrace
{
    /// <summary>Quiet frames in a row after the first that end the launch.</summary>
    public const int SettleFrames = 120;

    private static readonly List<LaunchSpan> Spans = [];
    private static readonly List<(string Name, double Ms)> Marks = [];
    private static readonly long Origin = ProcessStart();
    private static int _open;
    private static int _frames;
    private static int _quiet;
    private static long _lastActivity;
    private static bool _done;

    /// <summary>Called once the launch has settled, with what it recorded.</summary>
    public static event Action? Settled;

    /// <summary>True until the launch settles: spans are recorded only while it is.</summary>
    public static bool Active => !_done;

    /// <summary>Ms from <c>run.sh</c> starting <c>dotnet run</c> to this process starting (the build check); null outside run.sh.</summary>
    public static double? BeforeProcessMs { get; } = Before();

    /// <summary>Ms after the first frame at which the launch is called done even if it never went quiet.</summary>
    public const double Deadline = 60_000;

    /// <summary>A frame this long counts as still loading (a Debug build's steady frame can pass 50 ms).</summary>
    public const double SlowFrame = 150;

    /// <summary>Why the last busy frame counted as busy.</summary>
    public static string Busy { get; private set; } = "";

    /// <summary>Set when the deadline, not quiet, ended the launch: what was still going on.</summary>
    public static string? Unsettled { get; private set; }

    private static readonly Dictionary<long, string> OpenSpans = [];
    private static long _nextOpen;

    /// <summary>The spans open right now, by name.</summary>
    public static string[] Open()
    {
        lock (OpenSpans)
            return [.. OpenSpans.Values];
    }

    private static string[] OpenNow()
    {
        lock (OpenSpans)
            return [.. OpenSpans.Values.Take(8)];
    }

    /// <summary>The first frame's end, ms since the process started; null before it.</summary>
    public static double? FirstFrameMs { get; private set; }

    /// <summary>When the launch settled, ms since the process started.</summary>
    public static double? SettledMs { get; private set; }

    public static double NowMs => Ms(Stopwatch.GetTimestamp());

    private static double Ms(long ticks) => (ticks - Origin) * 1000.0 / Stopwatch.Frequency;

    /// <summary>Times what runs until the returned value is disposed: <c>using var _ = LaunchTrace.Span("fonts");</c>.</summary>
    public static Scope Span(string name) => _done ? default : new Scope(name);

    private static long _ready;

    /// <summary>The host has made everything and is about to draw: the first frame is timed from here.</summary>
    public static void Ready()
    {
        if (_ready != 0)
            return;
        Step(null);
        _ready = Stopwatch.GetTimestamp();
        Mark("constructed");
    }

    [ThreadStatic] private static string? _step;
    [ThreadStatic] private static long _stepStart;

    /// <summary>
    /// Ends this thread's current step and starts the next, for code that runs as a list of steps (the host's start-up);
    /// null just ends it.
    /// </summary>
    public static void Step(string? name)
    {
        long now = Stopwatch.GetTimestamp();
        if (_step is { } previous)
            Add(previous, _stepStart, now);
        _step = _done ? null : name;
        _stepStart = now;
    }

    /// <summary>Records a stretch that was timed elsewhere (a frame phase), in stopwatch ticks.</summary>
    public static void Add(string name, long start, long end)
    {
        if (_done)
            return;
        Thread thread = Thread.CurrentThread;
        lock (Spans)
            Spans.Add(new LaunchSpan(name, thread.ManagedThreadId, thread.Name ?? "", Ms(start), Ms(end)));
    }

    /// <summary>A moment worth a line on the timeline (window up, first frame).</summary>
    public static void Mark(string name)
    {
        if (_done)
            return;
        lock (Spans)
            Marks.Add((name, NowMs));
    }

    /// <summary>A frame was drawn: the first marks the first frame; enough quiet ones after it settle the launch.</summary>
    public static void Frame(long start, long end)
    {
        if (_done)
            return;
        _frames++;
        if (_frames == 1)
            start = Math.Max(start, _ready);
        bool busy = _frames == 1 || Volatile.Read(ref _open) > 0 || Interlocked.Exchange(ref _lastActivity, 0) != 0 || Ms(end) - Ms(start) > SlowFrame;
        if (_frames == 1)
            FirstFrameMs = Ms(end);
        // A quiet frame (nothing loaded in it, nothing slow) isn't worth a line.
        if (busy)
            Add(_frames == 1 ? "first frame" : $"frame {_frames}", start, end);
        if (busy)
            Busy = Volatile.Read(ref _open) > 0 ? "a span still open" : Ms(end) - Ms(start) > SlowFrame ? $"a frame over {SlowFrame} ms" : "a span ended in the frame";
        _quiet = busy ? 0 : _quiet + 1;
        bool late = FirstFrameMs is { } firstAt && Ms(end) - firstAt > Deadline;
        if (_quiet < SettleFrames && !late)
            return;
        SettledMs = NowMs;
        if (late && _quiet < SettleFrames)
            Unsettled = $"still busy {Deadline / 1000:0} s after the first frame (last reason: {Busy}; open: {string.Join(", ", OpenNow())})";
        _done = true;
        Settled?.Invoke();
    }

    /// <summary>Everything recorded so far, by start.</summary>
    public static (LaunchSpan[] Spans, (string Name, double Ms)[] Marks) Snapshot()
    {
        lock (Spans)
        {
            LaunchSpan[] spans = [.. Spans];
            Array.Sort(spans, (a, b) => a.StartMs != b.StartMs ? a.StartMs.CompareTo(b.StartMs) : b.EndMs.CompareTo(a.EndMs));
            return (spans, [.. Marks]);
        }
    }

    public readonly struct Scope : IDisposable
    {
        private readonly string? _name;
        private readonly long _start;
        private readonly long _id;

        internal Scope(string name)
        {
            _name = name;
            _start = Stopwatch.GetTimestamp();
            _id = Interlocked.Increment(ref _nextOpen);
            lock (OpenSpans)
                OpenSpans[_id] = name;
            Interlocked.Increment(ref _open);
        }

        public void Dispose()
        {
            if (_name is null)
                return;
            lock (OpenSpans)
                OpenSpans.Remove(_id);
            Interlocked.Decrement(ref _open);
            Interlocked.Exchange(ref _lastActivity, 1);
            Add(_name, _start, Stopwatch.GetTimestamp());
        }
    }

    private static long ProcessStart()
    {
        long now = Stopwatch.GetTimestamp();
        try
        {
            TimeSpan since = DateTime.Now - Process.GetCurrentProcess().StartTime;
            return now - (long)(since.TotalSeconds * Stopwatch.Frequency);
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            return now;
        }
    }

    private static double? Before()
    {
        if (!long.TryParse(Environment.GetEnvironmentVariable("XANADU_LAUNCHED_AT"), out long epochNs))
            return null;
        try
        {
            DateTime launched = DateTime.UnixEpoch.AddTicks(epochNs / 100);
            double ms = (Process.GetCurrentProcess().StartTime.ToUniversalTime() - launched).TotalMilliseconds;
            return ms is > 0 and < 600_000 ? ms : null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }
}
