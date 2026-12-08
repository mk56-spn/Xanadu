using System;
using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Deterministic topological ordering of Doll 1 systems from explicit <c>after</c> edges and
/// SPIR-V read/write BDA slot edges, plus cache dependency group construction.
/// </summary>
internal static class SpineOrder
{
    public static Doll1Step[] Sort(IReadOnlyList<Doll1Step> steps, IReadOnlyList<IReadOnlyList<string>> explicitAfter)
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

        // 2. Data-flow edges from SPIR-V BDA slot reads/writes (RAW & WAW preserving author order)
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

        // Fallback if a cycle existed in explicit edges: append remaining in author order
        if (ordered.Count < n)
        {
            var seen = new HashSet<string>(ordered.Select(s => s.Name), StringComparer.Ordinal);
            foreach (Doll1Step s in steps)
            {
                if (seen.Add(s.Name))
                    ordered.Add(s);
            }
        }

        return [.. ordered];
    }

    public static IReadOnlyList<SpineCacheGroup> BuildCacheGroups(IReadOnlyList<Doll1Step> orderedSteps)
    {
        List<SpineCacheGroup> groups = [];
        int groupId = 0;
        foreach (Doll1Step step in orderedSteps)
        {
            if (!step.WritesOnlyCached)
                continue;
            groups.Add(new SpineCacheGroup(groupId++, step.ReadsSlots, step.WritesSlots));
        }
        return groups;
    }
}
