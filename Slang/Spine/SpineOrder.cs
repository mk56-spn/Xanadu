using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Deterministic topological ordering of Doll 1 systems from explicit <c>after</c> edges, event stream edges and
/// SPIR-V read/write BDA slot edges.
/// </summary>
internal static class SpineOrder
{
    public static Doll1Step[] Sort(IReadOnlyList<Doll1Step> steps, IReadOnlyList<IReadOnlyList<string>> explicitAfter,
        IReadOnlyList<(string From, string To)>? eventEdges = null)
    {
        int n = steps.Count;
        if (n <= 1)
            return [.. steps];

        var byName = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < n; i++)
            byName[steps[i].Name] = i;

        // Hard edges: explicit `after` constraints, and event streams (every emitter before the stream's sort step, the
        // sort step before every consumer). The author asked for these; a cycle among them is a compile error.
        var hard = new List<(int From, int To)>();
        for (int i = 0; i < n; i++)
        {
            foreach (string dep in explicitAfter[i])
            {
                if (byName.TryGetValue(dep, out int prev))
                    hard.Add((prev, i));
            }
        }
        if (eventEdges is not null)
        {
            foreach ((string from, string to) in eventEdges)
                if (byName.TryGetValue(from, out int f) && byName.TryGetValue(to, out int t))
                    hard.Add((f, t));
        }

        // Soft edges: data flow from SPIR-V BDA slot reads/writes (RAW & WAW), in author order.
        var soft = new List<(int From, int To)>();
        for (int i = 0; i < n; i++)
        {
            foreach (int w in steps[i].WritesSlots)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (Array.IndexOf(steps[j].ReadsSlots, w) >= 0 || Array.IndexOf(steps[j].WritesSlots, w) >= 0)
                        soft.Add((i, j));
                }
            }
        }

        var graph = new Graph(n);
        foreach ((int from, int to) in hard)
            graph.Add(from, to);
        foreach ((int from, int to) in soft)
            graph.Add(from, to);
        if (graph.Kahn(steps) is { } ordered)
            return ordered;

        // A cycle. Hard edges alone cycling is the author's error; otherwise author order closed a loop against an
        // `after` or an event edge (a system written before another it must follow, both writing commands), so the
        // data-flow edge gives way: it is kept only where it doesn't reverse what the hard edges already say.
        var hardOnly = new Graph(n);
        foreach ((int from, int to) in hard)
            hardOnly.Add(from, to);
        if (hardOnly.Kahn(steps) is null)
        {
            List<int> cycle = Cycle(steps, hardOnly.Next);
            static string Label(string name) => name.StartsWith(SpineEvents.SortPrefix, StringComparison.Ordinal)
                ? $"sort {name[SpineEvents.SortPrefix.Length..]}" : name;
            bool events = cycle.Any(i => steps[i].Name.StartsWith(SpineEvents.SortPrefix, StringComparison.Ordinal));
            throw new XsError("spine", 0,
                $"{(events ? "event" : "system")} ordering cycle: {string.Join(" -> ", cycle.Select(i => Label(steps[i].Name)))}");
        }
        foreach ((int from, int to) in soft)
        {
            if (!hardOnly.Reaches(to, from))
                hardOnly.Add(from, to);
        }
        return hardOnly.Kahn(steps) ?? throw new InvalidOperationException("Spine system order: data-flow edges cycled");
    }

    /// <summary>Steps as nodes, ordering edges between them.</summary>
    private sealed class Graph(int n)
    {
        private readonly HashSet<(int From, int To)> _edges = [];
        private readonly int[] _indegree = new int[n];
        public List<int>[] Next { get; } = [.. Enumerable.Range(0, n).Select(_ => new List<int>())];

        public void Add(int from, int to)
        {
            if (from == to || !_edges.Add((from, to)))
                return;
            Next[from].Add(to);
            _indegree[to]++;
        }

        /// <summary>Whether <paramref name="from"/> reaches <paramref name="to"/> along the edges.</summary>
        public bool Reaches(int from, int to)
        {
            var seen = new bool[n];
            var stack = new Stack<int>();
            stack.Push(from);
            while (stack.Count > 0)
            {
                int at = stack.Pop();
                if (at == to)
                    return true;
                if (seen[at])
                    continue;
                seen[at] = true;
                foreach (int next in Next[at])
                    stack.Push(next);
            }
            return false;
        }

        /// <summary>Kahn's algorithm with min-index tie-breaker (author order when independent); null on a cycle.</summary>
        public Doll1Step[]? Kahn(IReadOnlyList<Doll1Step> steps)
        {
            int[] indegree = [.. _indegree];
            var ready = new PriorityQueue<int, int>();
            for (int i = 0; i < n; i++)
            {
                if (indegree[i] == 0)
                    ready.Enqueue(i, i);
            }
            var ordered = new List<Doll1Step>(n);
            while (ready.Count > 0)
            {
                int cur = ready.Dequeue();
                ordered.Add(steps[cur]);
                foreach (int next in Next[cur])
                {
                    if (--indegree[next] == 0)
                        ready.Enqueue(next, next);
                }
            }
            return ordered.Count == n ? [.. ordered] : null;
        }
    }

    /// <summary>A cycle among the steps Kahn's algorithm couldn't place; empty when there is none.</summary>
    private static List<int> Cycle(IReadOnlyList<Doll1Step> steps, List<int>[] adj)
    {
        int n = steps.Count;
        int[] state = new int[n], parent = [.. Enumerable.Repeat(-1, n)];
        List<int> found = [];

        bool Visit(int at)
        {
            state[at] = 1;
            foreach (int next in adj[at])
            {
                if (state[next] == 1)
                {
                    found.Add(next);
                    for (int k = at; k != next && k >= 0; k = parent[k])
                        found.Add(k);
                    found.Reverse();
                    return true;
                }
                if (state[next] == 0)
                {
                    parent[next] = at;
                    if (Visit(next))
                        return true;
                }
            }
            state[at] = 2;
            return false;
        }

        for (int i = 0; i < n; i++)
            if (state[i] == 0 && Visit(i))
                break;
        return found;
    }
}
