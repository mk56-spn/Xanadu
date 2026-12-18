using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Xanadu.Bench;

/// <summary>
/// The run's numbers as two files: <c>results.json</c> (every setting, its spread and each entry's share) and
/// <c>graph.json</c>, a spec for <c>Tools/Graph</c> showing each setting's median cycles a frame.
/// </summary>
internal static class BenchResults
{
    private static readonly JsonSerializerOptions Written = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public static void Write(BenchSpec spec, BenchRun run, IReadOnlyList<string> entries, string folder)
    {
        Summary[] summaries = [.. run.Settings.Select((setting, k) => Summarise(setting, run.Samples[k], entries))];
        Save(System.IO.Path.Combine(folder, "results.json"), new
        {
            spec.Name,
            spec.Size,
            framesPerSetting = spec.Frames,
            unit = "GPU cycles summed over every thread, a frame; threads are invocations of the entry",
            settings = summaries,
        });
        Save(System.IO.Path.Combine(folder, "graph.json"), Graph(spec, run.Settings, summaries));
        foreach (Summary summary in summaries)
            Console.WriteLine($"{summary.Label,-40} {summary.CyclesPerFrame.Median,16:N0} cycles a frame  " +
                $"(p10 {summary.CyclesPerFrame.P10:N0}, p90 {summary.CyclesPerFrame.P90:N0})  {summary.CyclesPerThread,8:N0} a thread");
    }

    private static Summary Summarise(BenchSetting setting, List<BenchSample> samples, IReadOnlyList<string> entries)
    {
        double cycles = samples.Sum(s => s.TotalCycles), threads = samples.Sum(s => s.TotalThreads);
        // An entry that never ran (a lone shade's, when the stack draws through its systems) is left out.
        Entry[] each = [.. entries.Select((name, k) => new Entry(name,
            Spread.Of(samples.Select(s => k < s.Cycles.Length ? s.Cycles[k] : 0)).Median,
            Per(samples.Sum(s => k < s.Cycles.Length ? s.Cycles[k] : 0), samples.Sum(s => k < s.Threads.Length ? s.Threads[k] : 0)),
            samples.Sum(s => k < s.Totals.Length ? s.Totals[k] : 0)))
            .Where(entry => entry.CyclesPerThread > 0)];
        return new Summary(setting.Label, setting.Values.ToDictionary(v => v.Name, v => v.Shown), samples.Count,
            Spread.Of(samples.Select(s => s.TotalCycles)), Spread.Of(samples.Select(s => s.TotalThreads)).Median, Per(cycles, threads), each);
    }

    private static double Per(double cycles, double threads) => threads == 0 ? 0 : Math.Round(cycles / threads, 1);

    /// <summary>
    /// The chart: a line over the one uniform when it is swept over three or more numbers, grouped bars when two are
    /// swept, else a bar a setting.
    /// </summary>
    private static object Graph(BenchSpec spec, IReadOnlyList<BenchSetting> settings, Summary[] summaries)
    {
        string title = spec.Title ?? $"{spec.Name}: GPU cycles a frame";
        string note = $"Median of {spec.Frames} frames a setting at {spec.Size[0]}x{spec.Size[1]}; " +
                      $"widest p10 to p90 spread {WidestSpread(summaries):0.#}% of its median.";
        string[] swept = [.. spec.Sweep.Keys];
        if (swept.Length == 1 && settings.Count >= 3 && settings.All(s => s.Values[0].Width == 1))
            return new
            {
                title, subtitle = "cycles a frame by " + swept[0], note, kind = "line", xLabel = swept[0], yLabel = "cycles a frame", yMin = 0,
                series = new[] { new { name = "median", points = settings.Select((s, k) => new[] { (double)s.Values[0].Value.X, summaries[k].CyclesPerFrame.Median }).ToArray() } },
            };
        if (swept.Length == 2)
        {
            string[] firsts = [.. settings.Select(s => s.Values[0].Shown).Distinct()];
            string[] seconds = [.. settings.Select(s => s.Values[1].Shown).Distinct()];
            return new
            {
                title, subtitle = $"cycles a frame by {swept[0]}, one bar a {swept[1]}", note, kind = "bar", x = firsts.Select(v => $"{swept[0]} {v}").ToArray(),
                yLabel = "cycles a frame",
                series = seconds.Select(second => new
                {
                    name = $"{swept[1]} {second}",
                    values = firsts.Select(first => summaries[Index(settings, first, second)].CyclesPerFrame.Median).ToArray(),
                }).ToArray(),
            };
        }

        return new
        {
            title, subtitle = "cycles a frame by setting", note, kind = settings.Count > 6 ? "hbar" : "bar",
            x = summaries.Select(s => s.Label).ToArray(), yLabel = "cycles a frame",
            series = new[] { new { name = "median", values = summaries.Select(s => s.CyclesPerFrame.Median).ToArray() } },
        };
    }

    private static int Index(IReadOnlyList<BenchSetting> settings, string first, string second)
    {
        for (int k = 0; k < settings.Count; k++)
            if (settings[k].Values[0].Shown == first && settings[k].Values[1].Shown == second)
                return k;
        throw new InvalidOperationException("a combination is missing");
    }

    private static double WidestSpread(Summary[] summaries) =>
        summaries.Max(s => s.CyclesPerFrame.Median == 0 ? 0 : (s.CyclesPerFrame.P90 - s.CyclesPerFrame.P10) / s.CyclesPerFrame.Median * 100);

    private static void Save(string path, object value) => System.IO.File.WriteAllText(path, JsonSerializer.Serialize(value, Written));

    private sealed record Summary(string Label, Dictionary<string, string> Values, int Samples, Spread CyclesPerFrame,
        double ThreadsPerFrame, double CyclesPerThread, Entry[] Entries);

    private sealed record Entry(string Name, double CyclesPerFrame, double CyclesPerThread, double CyclesTotal);

    private sealed record Spread(double Median, double P10, double P90)
    {
        public static Spread Of(IEnumerable<double> values)
        {
            double[] sorted = [.. values.Order()];
            return sorted.Length == 0 ? new Spread(0, 0, 0) : new Spread(At(sorted, 0.5), At(sorted, 0.1), At(sorted, 0.9));
        }

        private static double At(double[] sorted, double share) => Math.Round(sorted[(int)Math.Round(share * (sorted.Length - 1))]);
    }
}
