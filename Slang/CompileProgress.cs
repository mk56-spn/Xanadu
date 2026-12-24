using System;
using System.Collections.Generic;
using System.Threading;

namespace Xanadu.Slang;

/// <summary>
/// How far a compile is, for whoever waits for it to say: what it is doing, how many of how many are done, and since when
/// nothing moved. The compiler and the driver's builds report to <see cref="Current"/>, on whichever threads they run. It
/// is also how a compile is stopped: what runs in a library or the driver goes on to its end, and nothing more is begun.
/// </summary>
public sealed class CompileProgress
{
    /// <summary>A step says which are left by name once they are this few: what holds everything up.</summary>
    private const int Named = 3;

    private static readonly AsyncLocal<CompileProgress?> Reports = new();

    private readonly CancellationTokenSource _stop = new();
    private readonly List<string> _left = [];
    private readonly long _startedAt = Environment.TickCount64;
    private string _step = "Reading the code";
    private int _total;
    private long _movedAt = Environment.TickCount64;

    /// <summary>The compile this one waits for, which another asked for first.</summary>
    private CompileProgress? _waitsFor;

    /// <summary>What this thread, and the tasks it starts, reports to; null when nobody asked.</summary>
    public static CompileProgress? Current => Reports.Value;

    public CancellationToken Stop => _stop.Token;

    public bool Stopped => _stop.IsCancellationRequested;

    public void Cancel() => _stop.Cancel();

    /// <summary>How long ago it was asked for.</summary>
    public TimeSpan Taken => TimeSpan.FromMilliseconds(Environment.TickCount64 - _startedAt);

    /// <summary>How long nothing was finished.</summary>
    public TimeSpan Still
    {
        get
        {
            if (Volatile.Read(ref _waitsFor) is { } other)
                return other.Still;
            lock (_left)
                return TimeSpan.FromMilliseconds(Environment.TickCount64 - _movedAt);
        }
    }

    /// <summary>What it is doing, in a few words: "Building for the GPU, 71 of 73: LayoutRichText".</summary>
    public string Doing
    {
        get
        {
            if (Volatile.Read(ref _waitsFor) is { } other)
                return other.Doing;
            lock (_left)
            {
                string counted = _total == 0 ? _step : $"{_step}, {_total - _left.Count} of {_total}";
                return _left.Count is > 0 and <= Named ? $"{counted}: {_left[0]}" : counted;
            }
        }
    }

    /// <summary>Runs <paramref name="work"/> with what it does reported here.</summary>
    public T Run<T>(Func<T> work)
    {
        CompileProgress? before = Reports.Value;
        Reports.Value = this;
        try
        {
            return work();
        }
        finally
        {
            Reports.Value = before;
        }
    }

    /// <summary>A step begins, of <paramref name="parts"/> by name; throws when the compile was stopped.</summary>
    public void Begin(string step, IEnumerable<string>? parts = null)
    {
        _stop.Token.ThrowIfCancellationRequested();
        lock (_left)
        {
            (_step, _movedAt) = (step, Environment.TickCount64);
            _left.Clear();
            _left.AddRange(parts ?? []);
            _total = _left.Count;
        }
    }

    /// <summary>One part of the step is done. Any thread.</summary>
    public void Done(string part)
    {
        lock (_left)
            if (_left.Remove(part))
                _movedAt = Environment.TickCount64;
    }

    /// <summary>What it says is <paramref name="other"/>'s from here on, or its own again with null.</summary>
    internal void WaitFor(CompileProgress? other) => Volatile.Write(ref _waitsFor, ReferenceEquals(other, this) ? null : other);
}
