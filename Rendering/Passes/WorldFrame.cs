using System.Collections.Generic;
using Xanadu.Rendering.Frame;
using Xanadu.Rendering.Kept;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Passes;

/// <summary>One step's prelude as <see cref="GraphRunner"/> runs it: what it found out before running a node.</summary>
internal sealed class PreludeRun
{
    public int S;
    public Step Step;
    public CanvasMaterial Material = null!;
    public CanvasEffect Effect = null!;
    public bool First;
    public GraphPlan Plan = null!;
    public BuildBuffers? Kept;
    public bool Item;
    public IReadOnlyList<GraphNode> Nodes = [];

    /// <summary>The first node after its world groups: where its own part of the prelude starts.</summary>
    public int From;
}

/// <summary>
/// The world's groups for every stack at once (Docs/render-graph.md "The world"): each stack's graph starts with its
/// groups, each ending in the world's flush. The frame runs the library's groups once each, in their order, with every
/// stack's systems for it, then one flush for all, then each stack's queries listed again. A stack's own group sits in the
/// gap its <see cref="GraphGroup.Gap"/> names, after the library group and before the next, stacks in prelude order.
/// </summary>
internal sealed class WorldFrame
{
    private static readonly string[] FlushPasses = BuildQueries.FlushPasses;
    private const string Cleared = "queriesCleared", Refilled = "queriesGathered";

    /// <summary>One stack's part of a group: its systems' nodes, from Start to the world's flush at Flush.</summary>
    private readonly record struct Segment(PreludeRun Run, int RunIndex, int Local, int Gap, bool Own, int Start, int Flush);

    private readonly List<(PreludeRun Run, int Node)> _order = [];
    private readonly List<Segment> _segments = [];
    private readonly List<(PreludeRun Run, int Node)> _refills = [];
    private static readonly Comparison<Segment> ByPlace = (a, b) =>
        a.Gap != b.Gap ? a.Gap.CompareTo(b.Gap)
        : a.Own != b.Own ? a.Own.CompareTo(b.Own)
        : a.RunIndex != b.RunIndex ? a.RunIndex.CompareTo(b.RunIndex)
        : a.Local.CompareTo(b.Local);

    /// <summary>
    /// The nodes of every world group of the first <paramref name="count"/> of <paramref name="runs"/>, in the frame's
    /// order. Each run's <see cref="PreludeRun.From"/> is set past its groups.
    /// </summary>
    public IReadOnlyList<(PreludeRun Run, int Node)> Order(List<PreludeRun> runs, int count)
    {
        _order.Clear();
        _segments.Clear();
        _refills.Clear();
        for (int r = 0; r < count; r++)
            Split(runs[r], r);
        if (_segments.Count == 0)
            return _order;
        _segments.Sort(ByPlace);
        for (int k = 0; k < _segments.Count;)
        {
            // A library group is every stack's segment in its gap; a stack's own group is its one segment.
            int end = k + 1;
            if (!_segments[k].Own)
                while (end < _segments.Count && !_segments[end].Own && _segments[end].Gap == _segments[k].Gap)
                    end++;
            for (int m = k; m < end; m++)
                for (int n = _segments[m].Start; n < _segments[m].Flush; n++)
                    _order.Add((_segments[m].Run, n));
            for (int n = _segments[k].Flush; n < _segments[k].Flush + FlushPasses.Length; n++)
                _order.Add((_segments[k].Run, n));
            foreach ((PreludeRun run, int node) in _refills)
            {
                _order.Add((run, node));
                _order.Add((run, node + 1));
            }

            k = end;
        }

        return _order;
    }

    /// <summary>The run's groups as segments, when its nodes start with them as its build put them; none otherwise.</summary>
    private void Split(PreludeRun run, int index)
    {
        run.From = 0;
        if (!run.First || run.Effect.Compiled is not { Groups.Length: > 0, Build: { } build })
            return;
        int had = _segments.Count, refill = -1, n = 0;
        GraphGroup[] groups = run.Effect.Compiled.Groups;
        for (int g = 0; g < groups.Length; g++)
        {
            int start = n;
            while (n < run.Nodes.Count && Name(run, build, n) != FlushPasses[0])
                n++;
            if (!Flushes(run, build, n))
            {
                _segments.RemoveRange(had, _segments.Count - had);
                return;
            }

            _segments.Add(new Segment(run, index, g, groups[g].Gap, groups[g].Own, start, n));
            n += FlushPasses.Length;
            if (n + 1 < run.Nodes.Count && Name(run, build, n) == Cleared && Name(run, build, n + 1) == Refilled)
            {
                refill = n;
                n += 2;
            }
        }

        run.From = n;
        if (refill >= 0)
            _refills.Add((run, refill));
    }

    /// <summary>Whether the run's nodes from <paramref name="n"/> are the world's flush, every pass of it in order.</summary>
    private static bool Flushes(PreludeRun run, CompiledBuild build, int n)
    {
        if (n + FlushPasses.Length > run.Nodes.Count)
            return false;
        for (int k = 0; k < FlushPasses.Length; k++)
            if (Name(run, build, n + k) != FlushPasses[k])
                return false;
        return true;
    }

    private static string? Name(PreludeRun run, CompiledBuild build, int n) =>
        run.Nodes[n] is { Kind: NodeKind.Compute, Call.Picked: false, Call.Pass: var pass } ? build.Passes[pass].Name : null;
}
