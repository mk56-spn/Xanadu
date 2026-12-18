using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>What a stack's data is: a graph's buffer or image, or the frame it lands on.</summary>
public enum GraphResourceKind
{
    /// <summary>A graph's <c>List</c> or <c>Stored</c>, kept from frame to frame.</summary>
    Buffer,

    /// <summary>A graph's <c>Image</c>: each item's own (or the material's), for the frame unless kept or a history.</summary>
    Image,

    /// <summary>The target's depth: a present writes it, triangles test and write it, a mid-frame pass reads it.</summary>
    Depth,

    /// <summary>The target's colour: what the stack draws lands here, through its blend.</summary>
    Frame,

    /// <summary>A copy of the frame drawn so far, which a shade may sample.</summary>
    Screen,
}

/// <summary>How a pass touches a resource. Compute binds its buffers read-write, so "may write" is what it says there.</summary>
[Flags]
public enum GraphAccess
{
    Read = 1,
    Write = 2,
    ReadWrite = Read | Write,
}

/// <summary>One piece of data the stack's passes share: its kind, its name, and its bytes (0 when the host sizes it).</summary>
public sealed record GraphResource(GraphResourceKind Kind, string Name, long Bytes)
{
    /// <summary>For an image: its format, size and how long it lasts (<c>rgba16f · box · kept</c>); for a buffer, <c>shared</c> when it is the frame's; empty otherwise.</summary>
    public string Detail { get; init; } = "";

    /// <summary>What it is called in place of its kind: a world's <c>component</c>, <c>tag</c>, <c>pool</c>; null for its kind's name.</summary>
    public string? Called { get; init; }

    /// <summary>The world group (<see cref="StackGraph.Groups"/>) it belongs to, or -1 for none.</summary>
    public int Group { get; init; } = -1;
}

/// <summary>
/// One pass of the stack, in the order they first run this frame: its name, the brick it comes
/// from, whether it is compute, and for a BUILD pass how many times <c>build()</c> calls it and
/// the threads those calls run in all (0 for the brick's own passes, which run once).
/// </summary>
public sealed record GraphPass(string Name, StackRole Role, bool Compute, int Calls = 1, long Threads = 0)
{
    /// <summary>Where it runs around the job's render pass; mid-frame costs the item a pass break.</summary>
    public NodePlace Place { get; init; } = NodePlace.Prelude;

    /// <summary>It fills <c>[Cached]</c> images: it runs only when they go stale, not every frame (<see cref="GraphNode.Fills"/>).</summary>
    public bool Fills { get; init; }

    /// <summary>What sort of node it is: a <c>[Pass]</c>, a <c>[Pixels]</c> pass, a <c>[Draw]</c>, or the item's own quad.</summary>
    public NodeKind Kind { get; init; } = NodeKind.Compute;

    /// <summary>Passes the GPU picks between and sizes (<see cref="BuildPicked"/>): one box for the set, its threads unknown here.</summary>
    public bool Picked { get; init; }

    /// <summary>Sized on the GPU (<c>over: count</c> or <c>groups: count</c> from a buffer): its threads unknown here.</summary>
    public bool Indirect { get; init; }

    /// <summary>The world group (<see cref="StackGraph.Groups"/>) whose system it is, or -1 for none.</summary>
    public int Group { get; init; } = -1;
}

/// <summary>A pass touching a resource, by their places in <see cref="StackGraph.Passes"/> and <see cref="StackGraph.Resources"/>.</summary>
public readonly record struct GraphEdge(int Pass, int Resource, GraphAccess Access);

/// <summary>
/// A compiled stack as a render graph: the passes it runs this frame, every resource they
/// share, and who reads and writes what. The BUILD passes are the ones <c>build()</c> really
/// calls with the values as they are (one a pass, in the order first called, with its calls
/// counted), so a pass a value switches off isn't there. A compute pass's reads and writes are
/// what its compiled code does with each buffer, not the read-write binding it gets; a
/// graphics stage can only read. Kept state and pool items are as bound.
/// </summary>
public sealed class StackGraph
{
    private readonly List<GraphPass> _passes = [];
    private readonly List<GraphResource> _resources = [];
    private readonly List<GraphEdge> _edges = [];
    private readonly List<GraphGroup> _groups = [];

    public IReadOnlyList<GraphPass> Passes => _passes;

    public IReadOnlyList<GraphResource> Resources => _resources;

    public IReadOnlyList<GraphEdge> Edges => _edges;

    /// <summary>The world's groups whose systems this graph runs (<see cref="BuildWorld"/>), in order.</summary>
    public IReadOnlyList<GraphGroup> Groups => _groups;

    /// <summary>The blend the shade's colour lands on the frame through; it is set where the stack is placed.</summary>
    public const string BlendNote = "blend (where placed)";

    /// <summary>Whether it is a GPU world's: its resources are the world's own, which the watch passes can't copy out.</summary>
    public bool IsWorld { get; private init; }

    /// <summary>Why <c>build()</c> can't run with these values (a loop that won't end); null when it can.</summary>
    public string? ScheduleProblem { get; private init; }

    /// <summary>
    /// The graph of a compiled stack (the fragment <see cref="SlangShaders.CompileEffectBody"/> returns)
    /// with its values as <paramref name="uniform"/> reads them; every value at its default without one.
    /// It is the stack's <see cref="GraphPlan"/> as the renderer runs it, a schedule's calls of one pass gathered into one.
    /// </summary>
    public static StackGraph Of(CompiledShader fragment, Func<string, BuildValue?>? uniform = null)
    {
        GraphPlan plan = GraphPlan.Of(fragment, uniform);
        var graph = new StackGraph { ScheduleProblem = plan.Problem };
        graph._groups.AddRange(fragment.Groups);
        int frame = graph.Resource(GraphResourceKind.Frame, "frame", 0);
        int depth = graph.Resource(GraphResourceKind.Depth, "depth", 0);
        int[] buffers = fragment.Build is { } built
            ? [.. built.Shape.Buffers.Select((buffer, i) => graph.Resource(GraphResourceKind.Buffer, buffer.Name, built.Bytes[i], buffer.Shared ? "shared" : buffer.Source >= 0 ? "last frame" : buffer.Stored ? "one value" : ""))]
            : [];
        int[] images = [.. GraphPlan.Images(fragment).Select(image => graph.Resource(GraphResourceKind.Image, image.Name, 0, Detail(image)))];
        int screen = fragment.ReadsScreen || fragment.Build?.Passes.Any(pass => pass.ReadsScreen) == true
            ? graph.Resource(GraphResourceKind.Screen, "screen", 0)
            : -1;

        void Binds(int pass, IEnumerable<int> places, GraphAccess access)
        {
            foreach (int place in places)
                graph.Edge(pass, buffers[place], access);
        }

        // Compute binds read-write; what it does is in its code.
        void Uses(int pass, int[] places, GraphAccess[] access)
        {
            for (int k = 0; k < places.Length; k++)
                if (access[k] != 0)
                    graph.Edge(pass, buffers[places[k]], access[k]);
        }

        // A schedule's calls of one pass are one box, with its calls counted and its threads summed.
        var called = new Dictionary<int, int>();
        foreach (GraphNode node in plan.Nodes)
        {
            switch (node.Kind)
            {
                case NodeKind.Compute or NodeKind.Pixels or NodeKind.Draw when node.Call.Picked:
                {
                    // One box for the set, named for every pass in it, reading the commands that pick and size them.
                    int[] set = [.. Enumerable.Range(0, node.Call.PickedCount).Select(node.Call.PickedPass)];
                    int pass = graph.Pass(string.Join(" | ", set.Select(p => fragment.Build!.Passes[p].Name)), StackRole.Graph,
                        node.Kind != NodeKind.Draw, place: node.Place, fills: node.Fills, kind: node.Kind);
                    graph._passes[pass] = graph._passes[pass] with { Picked = true };
                    foreach (int p in set)
                    {
                        CompiledPass compiled = fragment.Build!.Passes[p];
                        Uses(pass, compiled.Buffers, compiled.Access);
                        for (int at = 0; at < compiled.Images.Length; at++)
                            if (compiled.ImageAccess[at] != 0)
                                graph.Edge(pass, images[compiled.Images[at]], compiled.ImageAccess[at]);
                        foreach (int image in compiled.Drawn?.Reads ?? [])
                            graph.Edge(pass, images[image], GraphAccess.Read);
                        foreach (int image in compiled.Sampled)
                            graph.Edge(pass, images[image], GraphAccess.Read);
                        if (compiled.ReadsScreen)
                            graph.Edge(pass, screen, GraphAccess.Read);
                        if (compiled.ReadsDepth)
                            graph.Edge(pass, depth, GraphAccess.Read);
                        if (compiled.Drawn is { } drawn)
                            Binds(pass, drawn.Vertex.StackBuffers.Union(drawn.Fragment.StackBuffers), GraphAccess.Read);
                    }
                    graph.Edge(pass, buffers[node.Call.Commands], GraphAccess.Read);
                    if (node.Kind == NodeKind.Draw && node.Call.OntoFrame)
                    {
                        graph.Edge(pass, frame, GraphAccess.Write);
                        graph.Edge(pass, depth, GraphAccess.ReadWrite);
                    }
                    else if (node.Kind == NodeKind.Draw)
                    {
                        for (int k = 0; k < DrawOutput.Most && node.Call.Target(k) != StackBuild.Run.None; k++)
                            graph.Edge(pass, images[(int)node.Call.Target(k)], GraphAccess.Write);
                        if (node.Call.DepthTarget != StackBuild.Run.None)
                            graph.Edge(pass, images[(int)node.Call.DepthTarget], GraphAccess.ReadWrite);
                    }
                    break;
                }

                // A watch's before copy runs only around a cut (GraphCut): a whole frame doesn't run it.
                case NodeKind.Compute when fragment.Build!.Passes[node.Call.Pass].Before:
                    break;

                case NodeKind.Draw when node.IsItemMesh:
                    graph.Shade(fragment, frame, depth, screen, Binds);
                    break;

                case NodeKind.Compute or NodeKind.Pixels or NodeKind.Draw:
                {
                    CompiledPass compiled = fragment.Build!.Passes[node.Call.Pass];
                    long threads = node.Kind == NodeKind.Draw || compiled.Indirect ? 0 : node.Call.Over > 0 ? node.Call.Over : (long)node.Call.Groups * compiled.Threads;
                    if (called.TryGetValue(node.Call.Pass, out int seen))
                    {
                        GraphPass was = graph._passes[seen];
                        graph._passes[seen] = was with { Calls = was.Calls + 1, Threads = was.Threads + threads };
                    }
                    else
                    {
                        int pass = graph.Pass(compiled.Name, StackRole.Graph, true, 1, threads, place: node.Place, fills: node.Fills, kind: node.Kind);
                        if (compiled.Indirect)
                            graph._passes[pass] = graph._passes[pass] with { Indirect = true };
                        called[node.Call.Pass] = seen = pass;
                        Uses(pass, compiled.Buffers, compiled.Access);
                        if (compiled.OverBuffer >= 0 && !compiled.Buffers.Contains(compiled.OverBuffer))
                            Binds(pass, [compiled.OverBuffer], GraphAccess.Read);
                        if (compiled.GroupsBuffer >= 0 && !compiled.Buffers.Contains(compiled.GroupsBuffer))
                            Binds(pass, [compiled.GroupsBuffer], GraphAccess.Read);
                        // A pass's images sit at bindings 0.. of set 1, in order: its code says which it reads and which it writes.
                        for (int at = 0; at < compiled.Images.Length; at++)
                            graph.Edge(pass, images[compiled.Images[at]], compiled.ImageAccess[at]);
                        foreach (int image in compiled.Drawn?.Reads ?? [])
                            graph.Edge(pass, images[image], GraphAccess.Read);
                        foreach (int image in compiled.Sampled)
                            graph.Edge(pass, images[image], GraphAccess.Read);
                        if (compiled.ReadsScreen)
                            graph.Edge(pass, screen, GraphAccess.Read);
                        if (compiled.ReadsDepth)
                            graph.Edge(pass, depth, GraphAccess.Read);
                        if (compiled.Drawn is { } drawn)
                        {
                            Binds(pass, drawn.Vertex.StackBuffers.Union(drawn.Fragment.StackBuffers), GraphAccess.Read);
                            if (drawn.CopiesBuffer >= 0)
                                Binds(pass, [drawn.CopiesBuffer], GraphAccess.Read);
                        }
                    }

                    // A draw writes the images its calls name.
                    if (node.Kind == NodeKind.Draw && node.Call.OntoFrame)
                    {
                        graph.Edge(seen, frame, GraphAccess.Write);
                        graph.Edge(seen, depth, GraphAccess.ReadWrite);
                    }
                    else if (node.Kind == NodeKind.Draw)
                    {
                        for (int k = 0; k < DrawOutput.Most && node.Call.Target(k) != StackBuild.Run.None; k++)
                            graph.Edge(seen, images[(int)node.Call.Target(k)], GraphAccess.Write);
                        if (node.Call.DepthTarget != StackBuild.Run.None)
                            graph.Edge(seen, images[(int)node.Call.DepthTarget], GraphAccess.ReadWrite);
                    }
                    break;
                }
            }
        }

        return graph;
    }

    /// <summary>A world's graph from its parts, each pass put in the group that names it.</summary>
    internal static StackGraph From(IEnumerable<GraphPass> passes, IEnumerable<GraphResource> resources, IEnumerable<GraphEdge> edges, IEnumerable<GraphGroup> groups)
    {
        var graph = new StackGraph { IsWorld = true };
        graph._groups.AddRange(groups);
        graph._passes.AddRange(passes.Select(pass => pass with { Group = GraphGroup.Of(pass.Name, graph._groups) }));
        graph._resources.AddRange(resources);
        graph._edges.AddRange(edges);
        return graph;
    }

    /// <summary>The item's quad: its deform places the corners (without one the host's standard quad does), its shade colours them.</summary>
    private void Shade(CompiledShader fragment, int frame, int depth, int screen, Action<int, IEnumerable<int>, GraphAccess> binds)
    {
        // A deform the IDE added for its camera isn't the stack's.
        if (fragment.Vertex is { Added: false } vertex)
        {
            int deform = Pass("deform", StackRole.Deform, false, place: NodePlace.Exit, kind: NodeKind.Draw);
            binds(deform, vertex.StackBuffers, GraphAccess.Read);
            // The triangles test the depth and, unless translucent, write it.
            Edge(deform, depth, vertex.Translucent ? GraphAccess.Read : GraphAccess.ReadWrite);
        }

        int shade = Pass("shade", StackRole.Shade, false, place: NodePlace.Exit, kind: NodeKind.Draw);
        binds(shade, fragment.StackBuffers, GraphAccess.Read);
        if (fragment.ReadsDepth)
            Edge(shade, depth, GraphAccess.Read);
        if (screen >= 0)
            Edge(shade, screen, GraphAccess.Read);
        Edge(shade, frame, GraphAccess.Write);
    }

    /// <summary>
    /// The graph as its author wrote it: without what the IDE generates around it (probes, prints, watches, its
    /// <c>xanadu…</c> passes and resources), and without their edges.
    /// </summary>
    public StackGraph Authored()
    {
        var authored = new StackGraph { ScheduleProblem = ScheduleProblem, IsWorld = IsWorld };
        authored._groups.AddRange(_groups);
        int[] passes = Kept(_passes, pass => pass.Name, authored._passes);
        int[] resources = Kept(_resources, resource => resource.Name, authored._resources);
        foreach (GraphEdge edge in _edges)
            if (passes[edge.Pass] >= 0 && resources[edge.Resource] >= 0)
                authored._edges.Add(edge with { Pass = passes[edge.Pass], Resource = resources[edge.Resource] });
        return authored;
    }

    /// <summary>Copies the ones not generated into <paramref name="into"/>; each one's new place, or -1 when left out.</summary>
    private static int[] Kept<T>(List<T> all, Func<T, string> name, List<T> into)
    {
        int[] places = new int[all.Count];
        for (int k = 0; k < all.Count; k++)
        {
            places[k] = Generated(name(all[k])) ? -1 : into.Count;
            if (places[k] >= 0)
                into.Add(all[k]);
        }

        return places;
    }

    /// <summary>Whether a name is the IDE's: every generated pass and resource starts with <c>xanadu</c>.</summary>
    public static bool Generated(string name) => name.StartsWith("xanadu", StringComparison.Ordinal);

    /// <summary>Whether anything the stack runs lands on the frame (a draw onto it, or the item's own quad): a picture to show.</summary>
    public bool DrawsFrame => _edges.Exists(edge => _resources[edge.Resource].Kind == GraphResourceKind.Frame && edge.Access.HasFlag(GraphAccess.Write));

    /// <summary>The passes that write a resource, then those that read it, in run order.</summary>
    public (IEnumerable<int> Writers, IEnumerable<int> Readers) Users(int resource) =>
        (_edges.Where(e => e.Resource == resource && e.Access.HasFlag(GraphAccess.Write)).Select(e => e.Pass).Distinct(),
         _edges.Where(e => e.Resource == resource && e.Access.HasFlag(GraphAccess.Read)).Select(e => e.Pass).Distinct());

    private int Pass(string name, StackRole role, bool compute, int calls = 1, long threads = 0, NodePlace place = NodePlace.Prelude,
        bool fills = false, NodeKind kind = NodeKind.Compute)
    {
        _passes.Add(new GraphPass(name, role, compute, calls, threads) { Place = place, Fills = fills, Kind = kind, Group = GraphGroup.Of(name, _groups) });
        return _passes.Count - 1;
    }

    private int Resource(GraphResourceKind kind, string name, long bytes, string detail = "")
    {
        _resources.Add(new GraphResource(kind, name, bytes) { Detail = detail });
        return _resources.Count - 1;
    }

    /// <summary>An image in a few words: its format, its size against the item's box, mip/layer info, and how long it lasts.</summary>
    private static string Detail(PlannedImage image)
    {
        string size = image.Kind == ImageKind.Texture3D ? $"{image.Size.Width}×{image.Size.Height}×{image.DepthOrLayers}"
            : image.Size.Fixed ? $"{image.Size.Width}×{image.Size.Height}"
            : image.Shared || image.View ? image.Size.Box ? "screen" : $"{image.Size.Scale:0.##}× screen"
            : image.Size.Box ? "box" : $"{image.Size.Scale:0.##}× box";
        if (image.Kind == ImageKind.Texture2DArray)
            size += $" × {image.DepthOrLayers} layers";
        string mips = image.Mips == 1 ? "" : image.Mips == 0 ? " · mips" : $" · {image.Mips} mips";
        string life = image.Life switch
        {
            ImageLife.Kept => " · kept",
            ImageLife.Cached => " · cached",
            ImageLife.History => " · last frame",
            _ => image.View ? " · view" : image.Shared ? " · shared" : "",
        };
        return $"{image.Format} · {size}{mips}{life}";
    }

    private void Edge(int pass, int resource, GraphAccess access)
    {
        for (int k = 0; k < _edges.Count; k++)
            if (_edges[k].Pass == pass && _edges[k].Resource == resource)
            {
                _edges[k] = _edges[k] with { Access = _edges[k].Access | access };
                return;
            }
        _edges.Add(new GraphEdge(pass, resource, access));
    }
}
