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

        var edges = new HashSet<(int From, int To)>();
        var indegree = new int[n];
        var adj = new List<int>[n];
        for (int i = 0; i < n; i++)
            adj[i] = [];

        void AddEdge(int from, int to)
        {
            if (from == to || !edges.Add((from, to)))
                return;
            adj[from].Add(to);
            indegree[to]++;
        }

        // 1. Explicit `after` constraints
        for (int i = 0; i < n; i++)
        {
            foreach (string dep in explicitAfter[i])
            {
                if (byName.TryGetValue(dep, out int prev))
                    AddEdge(prev, i);
            }
        }

        // 2. Event streams: every emitter before the stream's sort step, the sort step before every consumer.
        if (eventEdges is not null)
        {
            foreach ((string from, string to) in eventEdges)
                if (byName.TryGetValue(from, out int f) && byName.TryGetValue(to, out int t))
                    AddEdge(f, t);
        }

        // 3. Data-flow edges from SPIR-V BDA slot reads/writes (RAW & WAW preserving author order)
        for (int i = 0; i < n; i++)
        {
            foreach (int w in steps[i].WritesSlots)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (Array.IndexOf(steps[j].ReadsSlots, w) >= 0 || Array.IndexOf(steps[j].WritesSlots, w) >= 0)
                        AddEdge(i, j);
                }
            }
        }

        // Kahn's algorithm with min-index tie-breaker (preserves author order when independent)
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
            foreach (int next in adj[cur])
            {
                if (--indegree[next] == 0)
                    ready.Enqueue(next, next);
            }
        }

        if (ordered.Count < n)
        {
            List<int> cycle = Cycle(steps, adj);
            if (eventEdges is { Count: > 0 } && cycle.Any(i => steps[i].Name.StartsWith(SpineEvents.SortPrefix, StringComparison.Ordinal)))
            {
                static string Label(string name) => name.StartsWith(SpineEvents.SortPrefix, StringComparison.Ordinal)
                    ? $"sort {name[SpineEvents.SortPrefix.Length..]}" : name;
                throw new XsError("spine", 0, $"event ordering cycle: {string.Join(" -> ", cycle.Select(i => Label(steps[i].Name)))}");
            }

            // Fallback if a cycle existed in explicit edges: append remaining in author order
            Console.Error.WriteLine("ORDER CYCLE: " + string.Join(" -> ", Cycle(steps, adj).Select(i => steps[i].Name)));
            var seen = new HashSet<string>(ordered.Select(s => s.Name), StringComparer.Ordinal);
            foreach (Doll1Step s in steps)
            {
                if (seen.Add(s.Name))
                    ordered.Add(s);
            }
        }

        return [.. ordered];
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
