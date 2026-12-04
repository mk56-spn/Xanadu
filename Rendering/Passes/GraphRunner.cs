using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.Rendering.Frame;
using Xanadu.Rendering.Gpu;
using Xanadu.Rendering.Kept;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;
using Entity = Friflo.Engine.ECS.Entity;
using EntityStore = Friflo.Engine.ECS.EntityStore;
using Buffer = MoonWorks.Graphics.Buffer;
using Texture = MoonWorks.Graphics.Texture;

namespace Xanadu.Rendering.Passes;

/// <summary>
/// The one runner for every stack's graph (Docs/render-graph.md) and the boundary between the render graph and its C#
/// management. Inputs enter via <see cref="Begin"/>, <see cref="Prelude"/>, <see cref="RunHosted"/>,
/// <see cref="MidFrame"/>, <see cref="DrawExits{TShade}"/> and <see cref="DrawHosted"/>; outputs leave via
/// <see cref="DrainReports"/>, <see cref="Problem"/> and <see cref="StepState"/>. Material GPU state
/// (<see cref="MaterialStore"/>), plans (<see cref="GraphPlan"/>), per-step images (<see cref="ItemSet"/>) and draw
/// bindings (<see cref="ImageDraws"/>) stay inside this boundary.
/// </summary>
internal sealed class GraphRunner : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly FrameTargets _targets;
    private readonly CanvasPipelines _pipelines;
    private readonly MaterialStore _materials;
    private readonly GraphResources _resources;
    private readonly ItemImages _images;
    private readonly ComputeNodes _compute;
    private readonly ImageDraws _draws;
    private readonly SharedOrder _order = new();
    private readonly GraphCut _cut = new();
    private readonly WorldFrame _world = new();
    private readonly List<PreludeRun> _runs = [];
    private GraphFrameIn _frame;
    private readonly List<ItemSet?> _sets = [];
    private readonly Dictionary<CanvasMaterial, (Texture?[] Images, bool Stale)> _materialSets = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<CanvasMaterial> _staleBuffers = new(ReferenceEqualityComparer.Instance);
    private readonly List<CanvasMaterial> _reporting = [];
    private readonly HashSet<CanvasMaterial> _reported = [];
    private readonly HashSet<int> _boxless = [];

    public GraphRunner(GraphicsDevice device, EntityStore cache, FrameTargets targets, CanvasPipelines pipelines,
        GlobalBindings globals, MaterialViews views, Dictionary<ulong, Texture> textures, GpuArray<CanvasVertex> vertices)
    {
        _device = device;
        _targets = targets;
        _pipelines = pipelines;
        _materials = new MaterialStore(cache);
        _resources = new GraphResources(device, _materials);
        _images = new ItemImages(device, targets, views);
        _compute = new ComputeNodes(device, targets, globals, _resources);
        _draws = new ImageDraws(device, targets, globals, _materials, textures, pipelines.PlainVertex, vertices);
    }

    /// <summary>Releases all GPU state kept for <paramref name="material"/> (its effect was dropped or recompiled away).</summary>
    public void Forget(CanvasMaterial material) => _materials.Forget(material);

    /// <summary>Whether any pass in <paramref name="effect"/>'s graph reads the canvas depth.</summary>
    public bool ReadsDepth(CanvasEffect effect) =>
        effect.Compiled.Build?.Passes.Any(pass => pass.ReadsDepth) == true;

    /// <summary>Whether <paramref name="material"/>'s graph breaks the render pass or reads the screen copy this frame.</summary>
    public GraphStepState StepState(CanvasMaterial? material, CanvasEffect effect)
    {
        GraphPlan plan = MaterialPlans.Of(_materials, material, effect);
        return new GraphStepState(plan.BreaksPass, plan.ReadsScreen);
    }

    /// <summary>
    /// Why <paramref name="material"/>'s graph can't run with its values this frame (a loop that won't end), or can't
    /// share one of its <c>[Shared]</c> images; null when it runs as written.
    /// </summary>
    public string? Problem(CanvasMaterial material) =>
        _materials.Find(material) is { IsNull: false } entity && entity.TryGetComponent(out LoweredGraph lowered)
            ? lowered.Plan.Problem ?? _images.Disagreement(lowered.Effect)
            : null;

    /// <summary>Starts the frame: last frame's images go back, nothing is taken yet.</summary>
    public void Begin(in GraphFrameIn frame)
    {
        _frame = frame;
        ListAddresses.Forget();
        _images.Begin(frame.Number);
        _sets.Clear();
        _materialSets.Clear();
        _staleBuffers.Clear();
        _reporting.Clear();
        CollectionsMarshal.SetCount(_sets, frame.StepCount);
        _boxless.Clear();
    }

    /// <summary>
    /// The preludes of steps <paramref name="from"/> to <paramref name="end"/>, before their jobs draw: a material's nodes
    /// the first time a step shows it, an item's nodes for every step, writers of shared resources first. Every stack's
    /// world groups run before anything else, together (<see cref="WorldFrame"/>). The views' steps run first and draw,
    /// then everyone else's, so any node may read a view.
    /// </summary>
    public void Prelude(CommandBuffer commands, List<Step> steps, int from, int end)
    {
        int count = 0;
        foreach (int s in _order.Of(steps, from, end, _pipelines))
            if (steps[s].Material is { } material)
            {
                if (count == _runs.Count)
                    _runs.Add(new PreludeRun());
                Prepare(commands, steps[s], s, material, _runs[count++]);
            }
        IReadOnlyList<(PreludeRun Run, int Node)> grouped = _world.Order(_runs, count);
        if (grouped.Count > 0)
        {
            using GpuScope worldScope = commands.Scope("world groups", whole: true);
            foreach ((PreludeRun run, int n) in grouped)
                if (run.Nodes[n].Place == NodePlace.Prelude)
                    Run(commands, run.Nodes[n], run.Effect, run.Step, run.S, ref run.Kept, run.Plan, n);
        }

        for (int r = 0; r < count; r++)
        {
            PreludeRun run = _runs[r];
            CompiledBuild? build = run.Effect.Compiled.Build;
            using GpuScope stackScope = run.Plan.Nodes.Count > 0 ? commands.Scope(GpuTimes.StackScope(run.Material.Shader), whole: true) : default;
            for (int n = run.From; n < run.Nodes.Count; n++)
            {
                GraphNode node = run.Nodes[n];
                // A draw counted on the GPU takes its count once a frame, wherever it draws, after the passes before it.
                if (run.First && run.Kept is { } counting && node.Kind == NodeKind.Draw && !node.IsItemMesh && build!.Passes[node.Call.Pass].Drawn!.CopiesBuffer >= 0)
                    GraphResources.Count(commands, counting, build, node.Call.Pass);
                if (node.Place == NodePlace.Prelude && (node.Scope == NodeScope.Material ? run.First : run.Item))
                    Run(commands, node, run.Effect, run.Step, run.S, ref run.Kept, run.Plan, n);
                // An exit reading images (only shared ones, perhaps) or covering the box takes the item's set here, before the pass.
                else if (run.Item && node is { Place: NodePlace.Exit, Kind: NodeKind.Draw } && !node.IsItemMesh
                         && build!.Passes[node.Call.Pass].Drawn is { } drawn && (drawn.Reads.Length > 0 || drawn.Sampled.Length > 0 || drawn.CoversBox))
                    Set(commands, run.Effect, run.Step, run.S, run.Plan);
            }
        }
    }

    /// <summary>What step <paramref name="s"/>'s prelude needs before its first node runs, its buffers turned and its caches judged.</summary>
    private void Prepare(CommandBuffer commands, Step step, int s, CanvasMaterial material, PreludeRun run)
    {
        CanvasEffect effect = _pipelines.Effect(material);
        bool first = _materials.FirstRun(material, _frame.Number);
        GraphPlan plan = first ? MaterialPlans.Lower(_materials, material, effect) : MaterialPlans.Of(_materials, material, effect);
        // A schedule's buffers exist from its first frame, whether or not its values call anything yet.
        BuildBuffers? kept = effect.Compiled.Build is null || !first ? null : _resources.For(commands, material, effect);
        if (kept is { } turning)
            GraphResources.Turn(turning, effect.Compiled.Build!);
        if (kept is { Reports: not null })
            _reporting.Add(material);
        if (kept is not null && effect.Compiled.Build!.Shape.CachesBuffers && _resources.Stale(material, Stamp(material, plan)))
            _staleBuffers.Add(material);
        run.S = s;
        run.Step = step;
        run.Material = material;
        run.Effect = effect;
        run.First = first;
        run.Plan = plan;
        run.Kept = kept;
        run.Item = step.Kind == StepKind.Effect;
        run.Nodes = Running(material, effect, plan);
        run.From = 0;
    }

    /// <summary>
    /// A material the host runs itself, showing on no item (the canvas stack, <see cref="CanvasStack"/>): its host lists
    /// sent, then its graph's compute nodes, now. False when its stack didn't compile as a graph.
    /// </summary>
    public bool RunHosted(CommandBuffer commands, CanvasMaterial material)
    {
        CanvasEffect effect = _pipelines.Effect(material);
        if (effect.Compiled.Build is not { } build)
            return false;
        if (!_materials.FirstRun(material, _frame.Number))
            return _materials.Built(material) is not null;
        GraphPlan plan = MaterialPlans.Lower(_materials, material, effect);
        BuildBuffers kept = _resources.For(commands, material, effect);
        GraphResources.Turn(kept, build);
        if (kept.Reports is not null)
            _reporting.Add(material);
        using (commands.Scope(GpuTimes.StackScope(material.Shader), whole: true))
        {
            IReadOnlyList<GraphNode> nodes = Running(material, effect, plan);
            _compute.Hosted(commands, effect, kept, nodes, material, Dt(material), Time(material));
            foreach (GraphNode node in nodes)
                if (node.Kind == NodeKind.Draw && !node.IsItemMesh && build.Passes[node.Call.Pass].Drawn!.CopiesBuffer >= 0)
                    GraphResources.Count(commands, kept, build, node.Call.Pass);
        }
        return true;
    }

    /// <summary>Runs a hosted pixel-only stack (e.g. <see cref="ScreenMipStack"/>) over the full frame and returns its images.</summary>
    public ItemSet? RunHostedPixels(CommandBuffer commands, CanvasMaterial material)
    {
        CanvasEffect effect = _pipelines.Effect(material);
        if (effect.Compiled.Build is null) return null;
        GraphPlan plan = MaterialPlans.Lower(_materials, material, effect);
        BuildBuffers kept = _resources.For(commands, material, effect);
        (int X, int Y, int W, int H) box = (0, 0, (int)_targets.Width, (int)_targets.Height);
        ItemSet set = _images.Take(commands, effect, default, 0, box, null, 0);
        var rest = new RestFrame(Vector2.Zero, new Vector2(_targets.Width, 0), new Vector2(0, _targets.Height));
        var step = new Step(StepKind.Effect, 0, 0, Material: material);
        using (commands.Scope(GpuTimes.StackScope(material.Shader), whole: true))
            foreach (GraphNode node in Running(material, effect, plan))
                if (node.Kind == NodeKind.Pixels)
                    _compute.Pixels(commands, effect, kept, set, rest, node.Call, step, Dt(material), Time(material));
        return set;
    }

    /// <summary>Runs one named draw of a hosted material (<see cref="CanvasStack"/>) inside the job's render pass.</summary>
    public bool DrawHosted(CommandBuffer commands, RenderPass pass, CanvasMaterial material, string drawName, uint first, uint count,
        ReadOnlySpan<TextureSamplerBinding> own, SampleCount samples, float time, bool depthOnly = false)
    {
        CanvasEffect effect = _pipelines.Effect(material);
        CompiledPass[] passes = effect.Compiled.Build!.Passes;
        int drawPass = Array.FindIndex(passes, p => p.Name == drawName && p.Drawn is not null);
        if (drawPass < 0) throw new InvalidOperationException($"{material.Shader} declares no draw {drawName}.");
        return _draws.Hosted(commands, pass, effect, material, drawPass, first, count, own, samples, time, depthOnly);
    }

    /// <summary>Drains every material whose staged host writes were uploaded this frame so the C# host can clear them.</summary>
    public void DrainUploaded(Action<CanvasMaterial> onUploaded) => _resources.DrainUploaded(onUploaded);

    /// <summary>The <c>[Reported]</c> buffers of every material whose graph ran this frame, copied for reading back (<see cref="GraphReports"/>): after the frame's last draw.</summary>
    public void Report(CommandBuffer commands)
    {
        foreach (CanvasMaterial material in _reporting)
        {
            _reported.Add(material);
            ref BuildBuffers kept = ref _materials.For(material).GetComponent<BuildBuffers>();
            GraphReports.Run(_device, commands, ref kept, kept.Effect.Compiled.Build!, material.Lists, _frame.Number);
        }
    }

    /// <summary>Before the frame: drains every reporting material's newest finished reports out to <paramref name="onReport"/>.</summary>
    public void DrainReports(long finished, GraphReportHandler onReport)
    {
        foreach (CanvasMaterial material in _reported)
        {
            Entity entity = _materials.For(material);
            if (entity.IsNull || !entity.HasComponent<BuildBuffers>())
                continue;
            ref BuildBuffers kept = ref entity.GetComponent<BuildBuffers>();
            if (kept.Effect.Compiled.Build is { } build)
                GraphReports.Read(material, ref kept, build, finished, onReport);
        }
    }

    /// <summary>Step <paramref name="s"/>'s mid-frame nodes, run between two halves of its job's pass.</summary>
    public void MidFrame(CommandBuffer commands, Step step, int s, CanvasEffect effect)
    {
        GraphPlan plan = MaterialPlans.Of(_materials, step.Material, effect);
        BuildBuffers? kept = null;
        using GpuScope stackScope = step.Material is { } mat ? commands.Scope(GpuTimes.StackScope(mat.Shader), whole: true) : default;
        IReadOnlyList<GraphNode> nodes = Running(step.Material, effect, plan);
        for (int n = 0; n < nodes.Count; n++)
            if (nodes[n].Place == NodePlace.MidFrame)
                Run(commands, nodes[n], effect, step, s, ref kept, plan, n);
    }

    /// <summary>
    /// Draws every exit node of step <paramref name="s"/>'s graph inside the active render pass; returns how many draws
    /// were issued.
    /// </summary>
    public int DrawExits(CommandBuffer commands, RenderPass pass, Step step, int s, CanvasEffect effect,
        SampleCount samples, in FrameUniforms clock, ref bool clocked)
    {
        int drawn = 0;
        GraphPlan plan = MaterialPlans.Of(_materials, step.Material, effect);
        foreach (GraphNode node in Running(step.Material, effect, plan))
        {
            if (node is not { Kind: NodeKind.Draw, Place: NodePlace.Exit })
                continue;
            if (node.IsItemMesh)
            {
                using GpuScope nodeScope = commands.Scope("shade");
                if (_draws.ExitMesh(commands, pass, step, effect, samples, clock, ref clocked))
                    drawn++;
            }
            else
            {
                RestFrame rest = step.Mesh is { } mesh && step.Start < mesh.Vertices.Count ? mesh.Vertices[(int)step.Start].Rest
                    : step.Copies > 0 ? new RestFrame(step.Transform.Origin, step.Transform.X, step.Transform.Y)
                    : new RestFrame(Vector2.Zero, new Vector2(_targets.Width, 0), new Vector2(0, _targets.Height));
                using GpuScope nodeScope = commands.Scope(effect.Compiled.Build!.Passes[node.Call.Pass].Name);
                if (_draws.Exit(commands, pass, effect, Images(s), rest, node.Call, step, samples, clock.Time))
                    drawn++;
                clocked = false;
            }
        }

        return drawn;
    }

    private IReadOnlyList<GraphNode> Running(CanvasMaterial? material, CanvasEffect effect, GraphPlan plan) =>
        _cut.Of(material, plan, effect.Compiled.Build);

    private ItemSet? Images(int s) => s < _sets.Count ? _sets[s] : null;

    private void Run(CommandBuffer commands, GraphNode node, CanvasEffect effect, Step step, int s, ref BuildBuffers? kept, GraphPlan plan, int nodeIndex)
    {
        CanvasMaterial material = step.Material!;
        kept ??= _resources.For(commands, material, effect);
        if (node.Kind == NodeKind.Compute)
        {
            // A cache a [Pass] fills is the material's: filled when its values move.
            if (node.Fills && !_staleBuffers.Contains(material) && !(effect.HasMaterialSet && MaterialSetStale(commands, material, effect, plan)))
                return;
            if (node.Call.Picked)
                _compute.Picked(commands, effect, kept.Value, MaterialSet(commands, material, effect, plan), node.Call, material, Dt(material), Time(material));
            else
                _compute.Pass(commands, effect, kept.Value, MaterialSet(commands, material, effect, plan), node.Call, material, Dt(material), Time(material));
            return;
        }

        if (Set(commands, effect, step, s, plan) is not { } set || (node.Fills && !set.Stale))
            return;
        ImageAliasing aliasing = plan.Aliasing;
        for (int k = 0; k < aliasing.FirstUse.Length; k++)
            if (aliasing.ClearOnFirstUse[k] && aliasing.FirstUse[k] == nodeIndex)
                ItemImages.ClearAliased(commands, set.Images[k], effect.Images[k]);
        RestFrame rest = step.Mesh!.Vertices[(int)step.Start].Rest;
        switch (node.Kind)
        {
            case NodeKind.Pixels:
                if (node.Call.Picked)
                    _compute.PickedPixels(commands, effect, kept.Value, set, rest, node.Call, step, Dt(material), Time(material));
                else
                    _compute.Pixels(commands, effect, kept.Value, set, rest, node.Call, step, Dt(material), Time(material));
                break;
            case NodeKind.Draw:
                _draws.Draw(commands, effect, kept.Value, set, _images, rest, node.Call, step, Time(material));
                break;
        }
    }

    /// <summary>Step <paramref name="s"/>'s images, taken at its first item node; null when its item has no box to work in.</summary>
    private ItemSet? Set(CommandBuffer commands, CanvasEffect effect, Step step, int s, GraphPlan plan)
    {
        if (_sets[s] is { } set)
            return set;
        if (_boxless.Contains(s))
            return null;
        if (step.Mesh is not { } mesh || step.Start >= mesh.Vertices.Count
            || GraphBounds.BoxOf(mesh.Vertices[(int)step.Start].Rest, step.Clip, _targets.Width, _targets.Height) is not { } box)
        {
            _boxless.Add(s);
            return null;
        }

        return _sets[s] = _images.Take(commands, effect, step.Kept, step.Start, box, MaterialSet(commands, step.Material!, effect, plan), Stamp(step.Material!, plan), plan.Aliasing);
    }

    private Texture?[]? MaterialSet(CommandBuffer commands, CanvasMaterial material, CanvasEffect effect, GraphPlan plan) =>
        effect.HasMaterialSet ? Taken(commands, material, effect, plan).Images : null;

    private bool MaterialSetStale(CommandBuffer commands, CanvasMaterial material, CanvasEffect effect, GraphPlan plan) => Taken(commands, material, effect, plan).Stale;

    private (Texture?[] Images, bool Stale) Taken(CommandBuffer commands, CanvasMaterial material, CanvasEffect effect, GraphPlan plan)
    {
        if (!_materialSets.TryGetValue(material, out (Texture?[] Images, bool Stale) set))
        {
            Texture?[] images = _images.Material(commands, material, effect, _materials.For(material), Stamp(material, plan), out bool stale);
            _materialSets[material] = set = (images, stale);
        }

        return set;
    }

    private float Time(CanvasMaterial? material) => material?.Clock?.Time ?? _frame.Time;

    private float Dt(CanvasMaterial material) => material.Clock?.Dt ?? _frame.Dt;

    private static long Stamp(CanvasMaterial material, GraphPlan plan)
    {
        ulong h = 14695981039346656037ul;
        static ulong Mix(ulong hash, ulong v) => (hash ^ v) * 1099511628211ul;
        if (plan.ReadsValues) h = Mix(h, (uint)material.Version);
        foreach (string name in plan.Cache.Params)
            h = material.Values.TryGetValue(name, out Vector4 v)
                ? Mix(Mix(Mix(Mix(h, BitConverter.SingleToUInt32Bits(v.X)), BitConverter.SingleToUInt32Bits(v.Y)), BitConverter.SingleToUInt32Bits(v.Z)), BitConverter.SingleToUInt32Bits(v.W))
                : material.Integers.TryGetValue(name, out int whole) ? Mix(h, (uint)whole)
                : material.Matrices.TryGetValue(name, out Matrix4x4 m) ? Mix(h, (uint)m.GetHashCode()) : Mix(h, 0x9E3779B97F4A7C15ul);
        foreach (string tex in plan.Cache.Textures)
            h = Mix(h, material.Textures.TryGetValue(tex, out Handle id) ? id.Id : 0ul);
        return unchecked((long)(plan.Cache.ReadsHostLists ? Mix(h, (uint)material.Lists.Version) : h));
    }

    public void Dispose()
    {
        _materials.Dispose();
        _resources.Dispose();
        _images.Dispose();
    }
}
