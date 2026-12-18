using System.Collections.Generic;
using Xanadu.Slang;

namespace Xanadu.Bench;

/// <summary>
/// The sweep, a step a frame: wait for the stack to run, then for each round and setting set the uniforms, let
/// <see cref="BenchSpec.Warmup"/> reported frames pass, and keep what each reported frame after it cost until the
/// round's share of frames is in. Frames are the read backs' own numbers, so a late or skipped read back still
/// divides by the frames it covers.
/// </summary>
internal sealed class BenchRun(BenchSpec spec, IBenchTarget target)
{
    private readonly BenchSetting[] _settings = spec.Settings();
    private readonly UniformValue[] _held = spec.Held();
    private readonly int _perRound = spec.Frames / spec.Rounds;
    private int _step = -1;
    private long _switchedAt, _measuredFrom, _lastFrame;
    private (ulong Cycles, ulong Threads)[]? _last;
    private bool _measuring;

    public IReadOnlyList<BenchSetting> Settings => _settings;

    /// <summary>Per setting, a sample per read back: cycles and threads a frame for each timed entry.</summary>
    public List<BenchSample>[] Samples { get; } = InitSamples(spec.Settings().Length);

    public bool Done => _step >= _settings.Length * spec.Rounds;

    /// <summary>What the bench is doing, for the screen.</summary>
    public string Status => _step < 0 ? $"compiling {spec.Name}…"
        : Done ? "done"
        : $"round {_step / _settings.Length + 1} of {spec.Rounds}  ·  {Current.Label}  ·  {(_measuring ? "measuring" : "settling")}";

    private BenchSetting Current => _settings[_step % _settings.Length];

    /// <summary>
    /// The held values and the first setting's, written before the target's first frame, so a value read once at start
    /// (the UI wall's <c>items</c>) is the swept one.
    /// </summary>
    public void Prime()
    {
        foreach (UniformValue value in _held)
            target.Set(value.Name, value.Value);
        if (_settings.Length > 0)
            foreach (UniformValue value in _settings[0].Values)
                target.Set(value.Name, value.Value);
    }

    /// <summary>One frame: false while the stack hasn't reported yet.</summary>
    public bool Step()
    {
        if (Done || !target.TryLaps(out ReadOnlySpan<byte> bytes, out long frame))
            return false;

        if (_step < 0)
        {
            foreach (UniformValue value in _held)
                target.Set(value.Name, value.Value);
            Next(frame);
            return true;
        }

        if (frame <= _lastFrame)
            return true;
        (ulong Cycles, ulong Threads)[] now = AutoLaps.Read(bytes);
        if (!_measuring)
        {
            if (frame >= _switchedAt + spec.Warmup)
            {
                _measuring = true;
                _measuredFrom = frame;
            }
        }
        else if (_last is not null)
            Samples[_step % _settings.Length].Add(BenchSample.Between(_last, now, frame - _lastFrame));

        _last = now;
        _lastFrame = frame;
        if (_measuring && frame >= _measuredFrom + _perRound)
            Next(frame);
        return true;
    }

    private void Next(long frame)
    {
        _step++;
        _measuring = false;
        _switchedAt = frame;
        if (Done)
            return;
        foreach (UniformValue value in Current.Values)
            target.Set(value.Name, value.Value);
    }

    private static List<BenchSample>[] InitSamples(int count)
    {
        var samples = new List<BenchSample>[count];
        for (int k = 0; k < count; k++)
            samples[k] = [];
        return samples;
    }
}

/// <summary>What the frames between two read backs cost, a frame: each entry's cycles and threads.</summary>
internal readonly record struct BenchSample(double[] Cycles, double[] Threads, double[] Totals)
{
    public double TotalCycles => Sum(Cycles);
    public double TotalThreads => Sum(Threads);

    public static BenchSample Between((ulong Cycles, ulong Threads)[] before, (ulong Cycles, ulong Threads)[] after, long frames)
    {
        var cycles = new double[after.Length];
        var threads = new double[after.Length];
        var totals = new double[after.Length];
        for (int k = 0; k < after.Length; k++)
        {
            totals[k] = (double)(after[k].Cycles - before[k].Cycles);
            cycles[k] = totals[k] / frames;
            threads[k] = (double)(after[k].Threads - before[k].Threads) / frames;
        }

        return new BenchSample(cycles, threads, totals);
    }

    private static double Sum(double[] values)
    {
        double total = 0;
        foreach (double v in values)
            total += v;
        return total;
    }
}
