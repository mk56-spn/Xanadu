using System.Collections.Generic;
using System.Linq;
using Xanadu.Core.Diagnostics;
using Xanadu.Host.Autopsy;

namespace Xanadu.Tools.DevTools.Launch;

/// <summary>
/// <c>launch --dump[=app]</c>: one launch, process start to settled (<see cref="LaunchTrace"/>), as text: the milestones,
/// where the time went by kind (self time, so nothing counts twice), then each thread's spans as a tree with the untraced
/// gaps on the frame thread shown.
/// </summary>
internal static class LaunchDump
{
    private const double Shown = 1, Gap = 5;
    private const int MostChildren = 12;

    private sealed class Node(LaunchSpan span)
    {
        public LaunchSpan Span { get; } = span;
        public List<Node> Children { get; } = [];
        public double Self => Span.Ms - Children.Sum(child => child.Span.Ms);
    }

    public static void Print(string? app, bool all)
    {
        List<LaunchRecord> records = LaunchStore.List();
        LaunchRecord? record = app is null ? records.FirstOrDefault() : records.Find(r => r.App == app);
        if (record is null)
        {
            Console.WriteLine(app is null ? "No launch recorded yet: ./run.sh devtools launch game|editor|labs|animator|shaders" : $"No launch recorded for '{app}'.");
            return;
        }

        double minimum = all ? 0 : Shown;
        Dictionary<int, List<Node>> threads = Trees(record.Spans);
        int main = record.Spans.FirstOrDefault(s => s.Name == "first frame") is { Name: not null } first ? first.Thread
            : record.Spans.Length > 0 ? record.Spans[0].Thread : 0;

        Console.WriteLine($"{record.App}: launched {record.Saved:yyyy-MM-dd HH:mm:ss}");
        Milestones(record);
        Console.WriteLine();
        ByKind(threads);
        foreach ((int thread, List<Node> roots) in threads.OrderBy(t => t.Key != main).ThenByDescending(t => t.Value.Sum(n => n.Span.Ms)))
        {
            double busy = roots.Sum(n => n.Span.Ms);
            if (busy < minimum)
                continue;
            string name = record.Spans.First(s => s.Thread == thread).ThreadName;
            Console.WriteLine();
            Console.WriteLine($"THREAD {thread}{(name.Length > 0 ? $" ({name})" : "")}{(thread == main ? " — the frame thread" : "")}: {busy:N0} ms traced");
            double at = 0;
            for (int r = 0; r < roots.Count; r++)
            {
                Node root = roots[r];
                // A run of frames with nothing inside: one line.
                int run = r;
                while (run + 1 < roots.Count && Plain(roots[run + 1]) && Plain(root))
                    run++;
                if (run - r >= 3)
                {
                    Node[] frames = [.. roots.Skip(r).Take(run - r + 1)];
                    Console.WriteLine($"  {At(root.Span.StartMs)}  {frames[^1].Span.EndMs - root.Span.StartMs,9:N1} ms  {frames.Length} frames, nothing loading: {frames.Average(f => f.Span.Ms):N1} ms each, slowest {frames.Max(f => f.Span.Ms):N1}");
                    at = frames[^1].Span.EndMs;
                    r = run;
                    continue;
                }
                if (thread == main && root.Span.StartMs - at > Gap)
                    Console.WriteLine($"  {At(at)}  {root.Span.StartMs - at,9:N1} ms  (untraced)");
                Write(root, 1, minimum);
                at = Math.Max(at, root.Span.EndMs);
            }
            if (thread == main && record.SettledMs is { } settled && settled - at > Gap)
                Console.WriteLine($"  {At(at)}  {settled - at,9:N1} ms  (untraced, quiet frames until settled)");
        }
    }

    private static void Milestones(LaunchRecord record)
    {
        if (record.BeforeProcessMs is { } before)
            Console.WriteLine($"  {"dotnet run: build check + process start",-46}{before,10:N0} ms   (before the process existed)");
        double host = record.Marks.FirstOrDefault(m => m.Name.StartsWith("host static init", StringComparison.Ordinal))?.Ms ?? 0;
        double constructed = record.Marks.FirstOrDefault(m => m.Name == "constructed")?.Ms ?? 0;
        Console.WriteLine($"  {"runtime start + Main, until the host",-46}{host,10:N0} ms");
        LaunchSpan[] steps = [.. record.Spans.Where(s => s.EndMs <= constructed + 0.01 && s.StartMs >= host - 0.01 && s.Thread == record.Spans.First().Thread)];
        foreach (LaunchSpan step in Tops(steps))
            Console.WriteLine($"    {step.Name,-44}{step.Ms,10:N0} ms");
        Console.WriteLine($"  {"constructed (host + exe)",-46}{constructed,10:N0} ms   after process start");
        if (record.FirstFrameMs is { } first)
            Console.WriteLine($"  {"first frame drawn",-46}{first,10:N0} ms   after process start");
        Console.WriteLine(record.SettledMs is { } settled
            ? $"  {(record.Unsettled is null ? "settled (" + LaunchTrace.SettleFrames + " quiet frames)" : "gave up waiting"),-46}{settled,10:N0} ms   after process start"
            : "  never settled: the exe closed while still loading");
        if (record.Unsettled is { } why)
            Console.WriteLine($"  NOT SETTLED: {why}");
        if (record.Open is { Length: > 0 } open)
            Console.WriteLine($"  open when saved: {string.Join(", ", open.Take(10))}");
        double total = (record.BeforeProcessMs ?? 0) + (record.SettledMs ?? record.Spans.DefaultIfEmpty().Max(s => s.EndMs));
        Console.WriteLine($"  {"TOTAL, typed to usable",-46}{total,10:N0} ms");
    }

    /// <summary>The spans not inside another, in order.</summary>
    private static IEnumerable<LaunchSpan> Tops(LaunchSpan[] spans)
    {
        double end = double.MinValue;
        foreach (LaunchSpan span in spans.OrderBy(s => s.StartMs).ThenByDescending(s => s.EndMs))
        {
            if (span.StartMs >= end - 0.001)
            {
                yield return span;
                end = span.EndMs;
            }
        }
    }

    private static void ByKind(Dictionary<int, List<Node>> threads)
    {
        var kinds = new Dictionary<string, (double Ms, int Count)>();
        void Add(Node node)
        {
            string kind = Kind(node.Span.Name);
            kinds[kind] = kinds.TryGetValue(kind, out var had) ? (had.Ms + node.Self, had.Count + 1) : (node.Self, 1);
            foreach (Node child in node.Children)
                Add(child);
        }
        foreach (Node root in threads.Values.SelectMany(roots => roots))
            Add(root);
        Console.WriteLine("WHERE THE TIME WENT (self time, every thread summed: threads overlap, so this can pass the wall time)");
        foreach ((string kind, (double ms, int count)) in kinds.OrderByDescending(k => k.Value.Ms).Where(k => k.Value.Ms >= 1))
            Console.WriteLine($"  {kind,-46}{ms,10:N0} ms  ×{count}");
    }

    /// <summary>A span's kind: its name up to the detail (<c>driver: compute pipeline build pass x</c> → <c>driver: compute pipeline</c>).</summary>
    private static string Kind(string name)
    {
        if (name.StartsWith("frame ", StringComparison.Ordinal))
            return "frames (own work, outside any span)";
        if (name.StartsWith("driver: ", StringComparison.Ordinal))
            return string.Join(' ', name.Split(' ').Take(3));
        if (name.StartsWith("slang ", StringComparison.Ordinal))
            return name[..(name.IndexOf(':') is > 0 and var colon ? colon : name.Length)];
        if (name.StartsWith("compile ", StringComparison.Ordinal))
            return "compile a stack (our C# around Slang)";
        if (name.StartsWith("warm ", StringComparison.Ordinal))
            return "warm a shipped effect (outside its compile)";
        return name;
    }

    private static Dictionary<int, List<Node>> Trees(LaunchSpan[] spans)
    {
        var threads = new Dictionary<int, List<Node>>();
        foreach (IGrouping<int, LaunchSpan> thread in spans.GroupBy(s => s.Thread))
        {
            var roots = new List<Node>();
            var open = new Stack<Node>();
            foreach (LaunchSpan span in thread.OrderBy(s => s.StartMs).ThenByDescending(s => s.EndMs))
            {
                while (open.Count > 0 && span.StartMs >= open.Peek().Span.EndMs - 0.001)
                    open.Pop();
                var node = new Node(span);
                (open.Count > 0 ? open.Peek().Children : roots).Add(node);
                open.Push(node);
            }
            threads[thread.Key] = roots;
        }
        return threads;
    }

    private static void Write(Node node, int depth, double minimum)
    {
        if (node.Span.Ms < minimum)
            return;
        string self = node.Children.Count > 0 ? $"  (self {node.Self:N1})" : "";
        Console.WriteLine($"{new string(' ', depth * 2)}{At(node.Span.StartMs)}  {node.Span.Ms,9:N1} ms  {node.Span.Name}{self}");
        List<Node> shown = [.. node.Children.Where(c => c.Span.Ms >= minimum)];
        if (shown.Count <= MostChildren)
        {
            foreach (Node child in shown)
                Write(child, depth + 1, minimum);
            return;
        }
        // Many alike (a stack's pipelines): the slowest, in order, and the rest summed.
        HashSet<Node> slowest = [.. shown.OrderByDescending(c => c.Span.Ms).Take(MostChildren - 2)];
        foreach (Node child in shown.Where(slowest.Contains))
            Write(child, depth + 1, minimum);
        Node[] rest = [.. shown.Where(c => !slowest.Contains(c))];
        Console.WriteLine($"{new string(' ', (depth + 1) * 2)}{"",9}  {rest.Sum(c => c.Span.Ms),9:N1} ms  … {rest.Length} more");
    }

    private static bool Plain(Node node) => node.Children.Count == 0 && node.Span.Name.StartsWith("frame ", StringComparison.Ordinal);

    private static string At(double ms) => $"@{ms / 1000,7:0.000}s";
}
