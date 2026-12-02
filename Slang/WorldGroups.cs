using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// The order a stack's world groups run in, and its systems' order within one (<see cref="BuildWorld"/>). The library's
/// groups come in their order; a stack's own <c>[Group(after: X)] struct Name {};</c> goes at the end of X's gap (after
/// what is already there), <c>[Group(before: X)]</c> just before X, and one saying neither after every library group.
/// The host merges every open stack's groups by <see cref="GraphGroup.Gap"/>, so the frame runs each library group once
/// for all of them.
/// </summary>
internal static class WorldGroups
{
    /// <summary>A group as declared: its name, and the group it says it goes after or before (null for neither).</summary>
    public sealed record Declared(string Name, int Index, string? Anchor, bool Before);

    /// <summary>
    /// The library's groups and <paramref name="own"/>, in run order, each with its gap: the place of the library group
    /// before it (-1 before the first).
    /// </summary>
    public static List<(string Name, bool Own, int Gap)> Arrange(List<string> library, List<Declared> own)
    {
        var order = new List<(string Name, bool Own)>(library.Select(name => (name, false)));
        var waiting = new List<Declared>(own.Where(group => !library.Contains(group.Name)));
        while (waiting.Count > 0)
        {
            Declared? next = waiting.FirstOrDefault(group => group.Anchor is null || order.Exists(placed => placed.Name == group.Anchor));
            if (next is null)
            {
                Declared stuck = waiting[0];
                throw waiting.Exists(group => group.Name == stuck.Anchor) || own.Exists(group => group.Name == stuck.Anchor)
                    ? new BuildProblem(stuck.Index, $"{string.Join(" and ", waiting.Select(group => group.Name))} each go after or before the other: anchor one on a library group.")
                    : new BuildProblem(stuck.Index, $"{stuck.Name} goes {(stuck.Before ? "before" : "after")} {stuck.Anchor}, which is no group: {string.Join(", ", library)}, or one this stack declares.");
            }

            waiting.Remove(next);
            int at;
            if (next.Anchor is null)
                at = order.Count;
            else
            {
                at = order.FindIndex(placed => placed.Name == next.Anchor);
                if (!next.Before)
                {
                    // After X: past X and everything already in X's gap, up to the next library group.
                    at++;
                    if (!order[at - 1].Own)
                        while (at < order.Count && order[at].Own)
                            at++;
                }
            }

            order.Insert(at, (next.Name, true));
        }

        var arranged = new List<(string Name, bool Own, int Gap)>();
        int gap = -1;
        foreach ((string name, bool isOwn) in order)
        {
            if (!isOwn)
                gap = library.IndexOf(name);
            arranged.Add((name, isOwn, gap));
        }

        return arranged;
    }

    /// <summary>The anchor of a <c>[Group(after: X)]</c> or <c>[Group(before: X)]</c>'s arguments, null when there are none.</summary>
    public static (string? Anchor, bool Before) Anchor(string args, string name, int index)
    {
        if (args.Trim().Length == 0)
            return (null, false);
        Match said = Regex.Match(args, @"^\s*(?<side>after|before)\s*:\s*(?<anchor>\w+)\s*$");
        if (!said.Success)
            throw new BuildProblem(index, $"{name} says where it runs as [Group(after: Sim)] or [Group(before: Geometry)].");
        return (said.Groups["anchor"].Value, said.Groups["side"].Value == "before");
    }

    /// <summary>
    /// A group's systems as declared, except that a writer of a component runs before its readers. A loop, or two writers
    /// of one component with nothing ordering them, is a <see cref="BuildProblem"/>.
    /// </summary>
    public static List<WorldSystem> Ordered(List<WorldSystem> members, string group)
    {
        int n = members.Count;
        var after = new List<int>[n];
        var waits = new int[n];
        for (int k = 0; k < n; k++)
            after[k] = [];
        for (int w = 0; w < n; w++)
            for (int r = 0; r < n; r++)
                if (w != r && members[w].Writes.Intersect(members[r].Reads).Any())
                {
                    after[w].Add(r);
                    waits[r]++;
                }

        var order = new List<int>();
        var ready = new SortedSet<int>(Enumerable.Range(0, n).Where(k => waits[k] == 0));
        while (ready.Count > 0)
        {
            int next = ready.Min;
            ready.Remove(next);
            order.Add(next);
            foreach (int r in after[next])
                if (--waits[r] == 0)
                    ready.Add(r);
        }

        if (order.Count < n)
        {
            string[] looped = [.. Enumerable.Range(0, n).Where(k => !order.Contains(k)).Select(k => members[k].Name)];
            throw new BuildProblem(members[Enumerable.Range(0, n).First(k => !order.Contains(k))].Index,
                $"{string.Join(" and ", looped)} read what each other write in {group}: put one in a later group.");
        }

        bool Reaches(int from, int to)
        {
            var seen = new HashSet<int>();
            var stack = new Stack<int>([from]);
            while (stack.Count > 0)
                foreach (int next in after[stack.Pop()])
                    if (next == to)
                        return true;
                    else if (seen.Add(next))
                        stack.Push(next);
            return false;
        }

        for (int a = 0; a < n; a++)
            for (int b = a + 1; b < n; b++)
                if (members[a].Writes.Intersect(members[b].Writes).FirstOrDefault() is { } clash && !Reaches(a, b) && !Reaches(b, a))
                    throw new BuildProblem(members[b].Index,
                        $"{members[a].Name} and {members[b].Name} both write {clash} in {group}, with nothing ordering them: put one in a later group.");
        return [.. order.Select(k => members[k])];
    }
}
