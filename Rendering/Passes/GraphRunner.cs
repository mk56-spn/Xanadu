using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.Rendering.Frame;
using Xanadu.Rendering.Gpu;
using Xanadu.Rendering.Kept;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;
using Entity = Friflo.Engine.ECS.Entity;
using Buffer = MoonWorks.Graphics.Buffer;
using Texture = MoonWorks.Graphics.Texture;

namespace Xanadu.Rendering.Passes;

/// <summary>
/// The one runner for every stack's graph (Docs/render-graph.md). Each stack is lowered to a <see cref="GraphPlan"/>;
/// its prelude runs before any job's render pass, in the plan's order: a material's nodes once a frame on its buffers,
/// an item's nodes for each item showing it, on that item's own images (<see cref="ItemImages"/>). Steps run their
/// preludes in tree order, but for <c>[Shared]</c> lists and images: writers first (<see cref="SharedOrder"/>); the
/// views' steps run and draw before everyone else's (<see cref="MaterialViews"/>). A mid-frame node runs
/// at its item's place between two halves of the pass; the exits draw inside the pass (<see cref="ExitDraws"/>). A
/// plain stack's plan is fixed, one shade exit, so it costs nothing here; a schedule is lowered again each frame with
/// its material's values.
/// </summary>
internal sealed class GraphRunner(GraphicsDevice device, CanvasFrame frame, FrameTargets targets, CanvasPipelines pipelines,
    MaterialStore materials, GlobalBindings globals, MaterialViews views) : IDisposable
{
    private readonly GraphResources _resources = new(device, materials);
    private readonly ItemImages _images = new(device, targets, views);
    private readonly ComputeNodes _compute = new(device, targets, globals);
    private readonly ImageDraws _draws = new(device, targets, globals, materials);
    private readonly SharedOrder _order = new();
    private readonly GraphCut _cut = new();

    /// <summary>The draw nodes: into the item's images here, onto the frame from the pass (<see cref="ImageDraws.Exit"/>).</summary>
    public ImageDraws Draws => _draws;

    /// <summary>Each step's images this frame, by its place in the frame's steps; null until its first item node.</summary>
    private readonly List<ItemSet?> _sets = [];

    /// <summary>
    /// Each material's own images this frame (and the frame's shared ones), for the materials whose graph has some, and
    /// whether their caches need filling; taken at their first use.
    /// </summary>
    private readonly Dictionary<CanvasMaterial, (Texture?[] Images, bool Stale)> _materialSets = new(ReferenceEqualityComparer.Instance);

    /// <summary>The materials whose <c>[Cached]</c> buffers need filling this frame.</summary>
    private readonly HashSet<CanvasMaterial> _staleBuffers = new(ReferenceEqualityComparer.Instance);

    /// <summary>The materials whose graphs ran this frame and report something, for <see cref="Report"/>.</summary>
    private readonly List<CanvasMaterial> _reporting = [];

    /// <summary>Every material that has copied reports, so they are read on frames its graph doesn't run.</summary>
    private readonly HashSet<CanvasMaterial> _reported = [];

    /// <summary>Steps whose item has no box to work in (off screen, or its quad cut on the GPU).</summary>
    private readonly HashSet<int> _boxless = [];


    /// <summary>The plan a material's stack runs this frame: its effect's fixed one, or its schedule lowered with its values.</summary>
    public GraphPlan Plan(CanvasMaterial? material, CanvasEffect effect)
    {
        if (effect.Compiled.Build is null || material is null)
            return effect.Plan;
        Entity entity = materials.Find(material);
        return !entity.IsNull && entity.TryGetComponent(out LoweredGraph lowered) ? lowered.Plan : effect.Plan;
    }

    /// <summary>The nodes of <paramref name="plan"/> that run this frame: all of them, or those a cut leaves (<see cref="GraphCut"/>). Walk it before asking again.</summary>
    public IReadOnlyList<GraphNode> Running(CanvasMaterial? material, CanvasEffect effect, GraphPlan plan) => _cut.Of(material, plan, effect.Compiled.Build);

    /// <summary>Why one of the effect's <c>[Shared]</c> images couldn't be shared last frame; null when every one was.</summary>
    public string? SharedProblem(CanvasEffect effect) => _images.Disagreement(effect);

    /// <summary>Step <paramref name="s"/>'s images this frame; null when its graph made none.</summary>
    public ItemSet? Images(int s) => s < _sets.Count ? _sets[s] : null;

    /// <summary>Starts the frame: last frame's images go back, nothing is taken yet.</summary>
    public void Begin()
    {
        ListAddresses.Forget();
        _images.Begin(frame.Number);
        _sets.Clear();
        _materialSets.Clear();
        _staleBuffers.Clear();
        _reporting.Clear();
        CollectionsMarshal.SetCount(_sets, frame.Steps.Count);
        _boxless.Clear();
    }

    /// <summary>
    /// The preludes of steps <paramref name="from"/> to <paramref name="end"/>, before their jobs draw: a material's nodes
    /// the first time a step shows it, an item's nodes for every step, writers of shared resources first. The views' steps
    /// run first and draw, then everyone else's, so any node may read a view.
    /// </summary>
    public void Prelude(CommandBuffer commands, int from, int end)
    {
        foreach (int s in _order.Of(frame.Steps, from, end, pipelines))
        {
            Step step = frame.Steps[s];
            if (step.Material is not { } material)
                continue;
            CanvasEffect effect = pipelines.Effect(material);
            bool first = materials.FirstRun(material, frame.Number);
            GraphPlan plan = first ? Lower(material, effect) : Plan(material, effect);
            // Before the buffers: what the host fills them with (words, the item's design space) goes up with them.
            if (first && effect.Compiled.Build is { Shape.Filled.Length: > 0 } asking && step.Mesh is { } mesh && step.Start < mesh.Vertices.Count)
                HostFills.Fill(material, asking.Shape.Filled, mesh.Vertices[(int)step.Start].Rest);
            // A schedule's buffers exist from its first frame, whether or not its values call anything yet.
            BuildBuffers? kept = effect.Compiled.Build is null || !first ? null : _resources.For(commands, material, effect);
            if (kept is { } turning)
                GraphResources.Turn(turning, effect.Compiled.Build!);
            if (kept is { Reports: not null })
                _reporting.Add(material);
            if (kept is not null && effect.Compiled.Build!.Shape.CachesBuffers && _resources.Stale(material, Stamp(material)))
                _staleBuffers.Add(material);
            // A particle mesh borrows the effect's shade only: its graph runs for the material's own items.
            bool item = step.Kind == StepKind.Effect;
            using GpuScope stackScope = plan.Nodes.Count > 0 ? commands.Scope(GpuTimes.StackScope(material.Shader)) : default;
            foreach (GraphNode node in Running(material, effect, plan))
            {
                // A draw counted on the GPU takes its count once a frame, wherever it draws, after the passes before it.
                if (first && kept is { } counting && node.Kind == NodeKind.Draw && effect.Compiled.Build!.Passes[node.Call.Pass].Drawn!.CopiesBuffer >= 0)
                    GraphResources.Count(commands, counting, effect.Compiled.Build, node.Call.Pass);
                if (node.Place == NodePlace.Prelude && (node.Scope == NodeScope.Material ? first : item))
                    Run(commands, node, effect, step, s, ref kept);
                // An exit reading images (only shared ones, perhaps) or covering the box takes the item's set here, before the pass.
                else if (item && node is { Place: NodePlace.Exit, Kind: NodeKind.Draw }
                         && effect.Compiled.Build!.Passes[node.Call.Pass].Drawn is { } drawn && (drawn.Reads.Length > 0 || drawn.CoversBox))
                    Set(commands, effect, step, s);
            }
        }
    }

    /// <summary>
    /// A material the host runs itself, showing on no item (the canvas stack, <see cref="CanvasStack"/>): its host lists
    /// sent, then its graph's compute nodes, now. Its buffers, or null when its stack has no graph.
    /// </summary>
    public Buffer[]? RunHosted(CommandBuffer commands, CanvasMaterial material)
    {
        CanvasEffect effect = pipelines.Effect(material);
        if (effect.Compiled.Build is not { } build || !materials.FirstRun(material, frame.Number))
            return materials.Built(material);
        GraphPlan plan = Lower(material, effect);
        BuildBuffers? kept = _resources.For(commands, material, effect);
        GraphResources.Turn(kept.Value, build);
        if (kept is { Reports: not null })
            _reporting.Add(material);
        using (commands.Scope(GpuTimes.StackScope(material.Shader)))
            _compute.Hosted(commands, effect, kept.Value, Running(material, effect, plan), material, Dt(material), Time(material));
        return kept.Value.Buffers;
    }

    /// <summary>The <c>[Reported]</c> buffers of every material whose graph ran this frame, copied for reading back (<see cref="GraphReports"/>): after the frame's last draw.</summary>
    public void Report(CommandBuffer commands)
    {
        foreach (CanvasMaterial material in _reporting)
        {
            _reported.Add(material);
            ref BuildBuffers kept = ref materials.For(material).GetComponent<BuildBuffers>();
            GraphReports.Run(device, commands, ref kept, kept.Effect.Compiled.Build!, material.Lists, frame.Number);
        }
    }

    /// <summary>Before the frame: every reporting material's newest finished reports, read into it.</summary>
    public void ReadReports(long finished)
    {
        foreach (CanvasMaterial material in _reported)
        {
            Entity entity = materials.For(material);
            if (entity.IsNull || !entity.HasComponent<BuildBuffers>())
                continue;
            ref BuildBuffers kept = ref entity.GetComponent<BuildBuffers>();
            if (kept.Effect.Compiled.Build is { } build)
                GraphReports.Read(material, ref kept, build, finished);
        }
    }

    /// <summary>Step <paramref name="s"/>'s mid-frame nodes, run between two halves of its job's pass.</summary>
    public void MidFrame(CommandBuffer commands, GraphPlan plan, CanvasEffect effect, Step step, int s)
    {
        BuildBuffers? kept = null;
        using GpuScope stackScope = step.Material is { } mat ? commands.Scope(GpuTimes.StackScope(mat.Shader)) : default;
        foreach (GraphNode node in Running(step.Material, effect, plan))
        {
            if (node.Place == NodePlace.MidFrame)
                Run(commands, node, effect, step, s, ref kept);
        }
    }

    private void Run(CommandBuffer commands, GraphNode node, CanvasEffect effect, Step step, int s, ref BuildBuffers? kept)
    {
        CanvasMaterial material = step.Material!;
        kept ??= _resources.For(commands, material, effect);
        if (node.Kind == NodeKind.Compute)
        {
            // A cache a [Pass] fills is the material's: filled when its values move.
            if (node.Fills && !_staleBuffers.Contains(material) && !(effect.HasMaterialSet && MaterialSetStale(commands, material, effect)))
                return;
            if (node.Call.Picked)
                _compute.Picked(commands, effect, kept.Value, node.Call, material, Dt(material), Time(material));
            else
                _compute.Pass(commands, effect, kept.Value, MaterialSet(commands, material, effect), node.Call, material, Dt(material), Time(material));
            return;
        }

        if (Set(commands, effect, step, s) is not { } set || (node.Fills && !set.Stale))
            return;
        RestFrame rest = step.Mesh!.Vertices[(int)step.Start].Rest;
        switch (node.Kind)
        {
            case NodeKind.Pixels:
                _compute.Pixels(commands, effect, kept.Value, set, rest, node.Call, step, Dt(material), Time(material));
                break;
            case NodeKind.Draw:
                _draws.Draw(commands, effect, kept.Value, set, rest, node.Call, step, Time(material));
                break;
        }
    }

    /// <summary>Step <paramref name="s"/>'s images, taken at its first item node; null when its item has no box to work in.</summary>
    private ItemSet? Set(CommandBuffer commands, CanvasEffect effect, Step step, int s)
    {
        if (_sets[s] is { } set)
            return set;
        if (_boxless.Contains(s))
            return null;
        // No corner on the CPU (a [Grid] cut on the GPU, which the compile refuses in a graph) or no box on screen: nothing to work in.
        if (step.Mesh is not { } mesh || step.Start >= mesh.Vertices.Count
            || ExitDraws.BoxOf(mesh.Vertices[(int)step.Start].Rest, step.Clip, targets.Width, targets.Height) is not { } box)
        {
            _boxless.Add(s);
            return null;
        }

        return _sets[s] = _images.Take(commands, effect, step.Kept, step.Start, box, MaterialSet(commands, step.Material!, effect), Stamp(step.Material!));
    }

    /// <summary>The material's own images and the frame's shared ones (<see cref="ItemImages.Material"/>); null when its graph has none.</summary>
    private Texture?[]? MaterialSet(CommandBuffer commands, CanvasMaterial material, CanvasEffect effect) =>
        effect.HasMaterialSet ? Taken(commands, material, effect).Images : null;

    /// <summary>Whether the material's own cached images need filling this frame.</summary>
    private bool MaterialSetStale(CommandBuffer commands, CanvasMaterial material, CanvasEffect effect) => Taken(commands, material, effect).Stale;

    private (Texture?[] Images, bool Stale) Taken(CommandBuffer commands, CanvasMaterial material, CanvasEffect effect)
    {
        if (!_materialSets.TryGetValue(material, out (Texture?[] Images, bool Stale) set))
        {
            Texture?[] images = _images.Material(commands, material, effect, materials.For(material), Stamp(material), out bool stale);
            _materialSets[material] = set = (images, stale);
        }

        return set;
    }

    /// <summary>The time a material's graph sees: its own clock's, or the frame's.</summary>
    public float Time(CanvasMaterial? material) => material?.Clock?.Time ?? frame.Time;

    private float Dt(CanvasMaterial material) => material.Clock?.Dt ?? frame.Dt;

    /// <summary>What a cache is filled against: the material's values and host buffers, as their versions.</summary>
    private static long Stamp(CanvasMaterial material) => ((long)material.Version << 32) | (uint)material.Lists.Version;

    /// <summary>The material's plan for this frame: a schedule lowered with its values, kept on its entity.</summary>
    private GraphPlan Lower(CanvasMaterial material, CanvasEffect effect)
    {
        if (effect.Compiled.Build is null)
            return effect.Plan;
        Entity entity = materials.For(material);
        bool had = entity.TryGetComponent(out LoweredGraph lowered) && lowered.Effect == effect;
        if (had && !lowered.Plan.ReadsValues && lowered.Plan.Problem is null)
            return lowered.Plan;
        if (!had)
            entity.AddComponent(lowered = new LoweredGraph(effect, new GraphPlan()));
        CompiledShader compiled = effect.Compiled;
        // Values that make the schedule impossible (a loop that won't end) leave it empty, its Problem saying why
        // (CanvasRenderer.GraphProblem): nothing of it runs.
        lowered.Plan.Lower(compiled, name => compiled.ScheduleValue(name, material.Values.TryGetValue(name, out Vector4 set) ? set : null));
        return lowered.Plan;
    }

    public void Dispose()
    {
        _resources.Dispose();
        _images.Dispose();
    }
}
