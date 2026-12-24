using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using XSlang.Compiler;
using Shader = MoonWorks.Graphics.Shader;

using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// The pipelines a world runs: a compute pipeline a step, and for each kind of pass a graphics pipeline a pair of
/// geometry and look. <see cref="Ahead"/> makes them all on other threads before the world, which then takes them
/// (<see cref="SpineReady"/>); a world made without that has a step's when it first runs.
/// </summary>
internal sealed class SpinePipelines : IDisposable
{
    /// <summary>A kind of pass: its colour format, samples and depth.</summary>
    public readonly record struct Target(TextureFormat Colour, SampleCount Samples, TextureFormat? Depth)
    {
        /// <summary>The final frame as every host draws it (<see cref="SpineSurfaces.BindFinalFrame"/>).</summary>
        public static readonly Target FinalFrame = new(TextureFormat.R8G8B8A8Unorm, SampleCount.One, SpineSurfaces.FinalDepth);

        /// <summary>Every kind of pass a world of <paramref name="plan"/> has: the final frame's and its Surface pools'.</summary>
        public static Target[] Of(SpinePlan plan) =>
        [
            .. plan.SurfacePools.Select(pool => new Target(SpineSurfaceMatch.ParseFormat(pool.Format), SampleCount.One, pool.DepthStencil ? SpineSurfaces.FinalDepth : null))
                .Prepend(FinalFrame).Distinct(),
        ];
    }

    private readonly GraphicsDevice _device;
    private readonly SpinePlan _plan;
    private readonly Dictionary<string, Doll1Step> _steps;
    private readonly Dictionary<(string Step, bool Args), ComputePipeline> _compute = [];
    /// <summary>The vertex sources: 0 the quad, then each corner system.</summary>
    private readonly Dictionary<int, Shader> _corners = [];
    private readonly Dictionary<int, Shader> _geometry = [];
    private readonly Dictionary<int, Shader> _fragments = [];
    private readonly Dictionary<Target, (GraphicsPipeline[] Quads, GraphicsPipeline[] Meshes)> _graphics = [];
    private readonly Dictionary<string, Lazy<ComputePipeline>> _later = [];
    private bool _ended;
    private ComputePipeline? _carry;

    public SpinePipelines(GraphicsDevice device, SpinePlan plan) : this(device, plan, [], [])
    {
    }

    private SpinePipelines(GraphicsDevice device, SpinePlan plan, List<(string Step, bool Args)> steps, Target[] kinds)
    {
        _device = device;
        _plan = plan;
        _steps = plan.Doll1Steps.ToDictionary(s => s.Name, StringComparer.Ordinal);
        _corners[0] = Load(plan.Runtime.QuadVertex, ShaderStage.Vertex, "spine:d2:quad");
        foreach (CornerShaderEntry corner in plan.Shaders.Corners)
            _corners[corner.Source] = Load(corner.Shader, ShaderStage.Vertex, $"spine:d2c:{corner.Name}");
        foreach (GeometryShaderEntry geometry in plan.Shaders.Geometry)
            _geometry[geometry.Id] = Load(geometry.Shader, ShaderStage.Vertex, $"spine:d2:{geometry.Id}"); // The device layer makes MeshEXT SPIR-V a mesh stage.
        foreach (FragmentShaderEntry fragment in plan.Shaders.Fragments)
            _fragments[fragment.Id] = Load(fragment.Shader, ShaderStage.Fragment, $"spine:d3:{fragment.Name}");

        List<Wanted> runtime = Runtime(plan);
        ComputePipeline[] made = [];
        Parallel.Invoke(
            () => made = Make(device, [.. runtime, .. steps.Select(step => WantedOf(_steps[step.Step], step.Args))]),
            () => Array.ForEach(kinds, kind => For(kind)));
        (Init, ArgsAll, Upload, Playback, Prep) = (made[0], made[1], made[2], made[3], (made[4], made[5], made[6]));
        Backdrop = (made[7], made[8]);
        Fused = made[9..runtime.Count];
        for (int i = 0; i < steps.Count; i++)
            _compute[steps[i]] = made[runtime.Count + i];
    }

    /// <summary>
    /// Every pipeline a world of <paramref name="plan"/> runs, made many at once: not the steps a fused run holds, nor
    /// the listing, the watch and the edits only an IDE asks for.
    /// </summary>
    public static SpinePipelines Ahead(GraphicsDevice device, SpinePlan plan) => new(device, plan, Steps(plan), Target.Of(plan));

    /// <summary>Has the driver build every program of <paramref name="plan"/>'s, what only an IDE asks for too, and nothing of them kept but on disk.</summary>
    public static void Build(GraphicsDevice device, SpinePlan plan)
    {
        using var made = new SpinePipelines(device, plan,
            [.. plan.Doll1Steps.SelectMany(step => step.Args is null ? new[] { (step.Name, false) } : [(step.Name, false), (step.Name, true)])], Target.Of(plan));
        _ = made.Carry;
    }

    /// <summary>Whether every program a world of <paramref name="plan"/> is sure to run is on disk as the driver built it.</summary>
    public static bool Kept(SpinePlan plan) => Runtime(plan).Concat(Steps(plan).Select(step => WantedOf(plan.Doll1Steps.First(s => s.Name == step.Step), step.Args)))
        .All(one => SpinePipelineCache.File(SpinePipelineCache.ComputeState, one.Shader.Spirv) is not { } file || SpinePipelineCache.Has(file));

    private static List<(string Step, bool Args)> Steps(SpinePlan plan)
    {
        HashSet<int> fused = [.. plan.Fused.SelectMany(run => Enumerable.Range(run.Start, run.Count))];
        List<(string Step, bool Args)> steps = [];
        for (int at = 0; at < plan.Doll1Steps.Count; at++)
        {
            Doll1Step step = plan.Doll1Steps[at];
            if (fused.Contains(at) || SpineWorldList.IsStep(step.Name) || SpineWatch.IsStep(step.Name) || step.Name == SpineEdits.Step)
                continue;
            steps.Add((step.Name, false));
            if (step.Args is not null && !step.Batched)
                steps.Add((step.Name, true));
        }
        return steps;
    }

    public ComputePipeline GetCompute(string stepName) => Get(stepName, args: false);

    /// <summary>The step's args entry: writes its indirect dispatch for the round.</summary>
    public ComputePipeline GetArgs(string stepName) => Get(stepName, args: true);

    private ComputePipeline Get(string step, bool args) => _compute.TryGetValue((step, args), out ComputePipeline? made)
        ? made
        : _compute[(step, args)] = !args && _later.TryGetValue(step, out Lazy<ComputePipeline>? later) ? later.Value : WantedOf(_steps[step], args).Make(_device);

    /// <summary>
    /// Whether a step's pipeline is there to run without waiting for the driver; the first time it isn't, has it made
    /// behind everything else (<see cref="SpineAhead.Later"/>). <see cref="GetCompute"/> makes it at once.
    /// </summary>
    public bool Ready(string step)
    {
        if (_compute.ContainsKey((step, false)))
            return true;
        if (_later.TryGetValue(step, out Lazy<ComputePipeline>? later))
            return later.IsValueCreated;
        _later[step] = later = new Lazy<ComputePipeline>(() => WantedOf(_steps[step], args: false).Make(_device));
        SpineAhead.Later(() =>
        {
            lock (_later)
                if (!_ended)
                    _ = later.Value;
        });
        return false;
    }

    private static Wanted WantedOf(Doll1Step step, bool args) => args
        ? new(step.Args!, 1, 1, $"spine:args:{step.Name}")
        : new(step.Shader, step.GroupSizeX, step.GroupSizeY, $"spine:d1:{step.Name}");

    /// <summary>
    /// The pipelines of a kind of pass: a quad or corner pair each, as draw prep numbers them, and a mesh pair each.
    /// </summary>
    public (GraphicsPipeline[] Quads, GraphicsPipeline[] Meshes) For(Target target)
    {
        if (_graphics.TryGetValue(target, out (GraphicsPipeline[] Quads, GraphicsPipeline[] Meshes) made))
            return made;
        IReadOnlyList<SpinePair> pairs = _plan.Shaders.Pairs;
        IReadOnlyList<GeometryShaderEntry> meshes = _plan.Shaders.Geometry;
        var all = new GraphicsPipeline[pairs.Count + meshes.Count];
        Parallel.For(0, all.Length, AtOnce, i =>
        {
            if (i < pairs.Count)
            {
                (int v, int f) = pairs[i];
                all[i] = Make(_corners[v], v == 0 ? _plan.Runtime.QuadVertex : _plan.Shaders.Corners.First(c => c.Source == v).Shader, -v, _plan.Shaders.Fragments[f], target);
            }
            else
            {
                GeometryShaderEntry mesh = meshes[i - pairs.Count];
                all[i] = Make(_geometry[mesh.Id], mesh.Shader, mesh.Id + 1, _plan.Shaders.Fragments[mesh.Fragment], target);
            }
        });
        return _graphics[target] = (all[..pairs.Count], all[pairs.Count..]);
    }

    /// <summary>As many as the driver builds at once.</summary>
    private static ParallelOptions AtOnce => new() { MaxDegreeOfParallelism = Math.Max(2, DeviceLayer.FarmWorkers) };

    /// <summary>Makes each of <paramref name="wanted"/>, the longest code first, after the driver built what it hasn't before (<see cref="SpineAhead"/>).</summary>
    private static ComputePipeline[] Make(GraphicsDevice device, Wanted[] wanted)
    {
        if (SpineAhead.Working)
            Built(wanted);
        var made = new ComputePipeline[wanted.Length];
        IEnumerable<int> order = Enumerable.Range(0, wanted.Length).OrderByDescending(i => wanted[i].Shader.Spirv.Length);
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(order, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering),
            AtOnce, i => made[i] = wanted[i].Make(device));
        return made;
    }

    /// <summary>Has the driver build each of <paramref name="wanted"/> it hasn't before, and waits for them, saying which (<see cref="CompileProgress"/>).</summary>
    private static void Built(Wanted[] wanted)
    {
        // As the code names it: without the stage before it and the number of its variant after.
        static string Plain(string name) => name[(name.LastIndexOf(':') + 1)..].Split("__")[0];
        CompileProgress? progress = CompileProgress.Current;
        (string Name, Task Done)[] asked = [.. wanted.Select(one => (Plain(one.Name), SpineAhead.Ask(one.Name, one.Shader, one.Images))).Where(one => !one.Item2.IsCompletedSuccessfully)];
        if (asked.Length == 0)
            return;
        progress?.Begin("Building for the GPU", asked.Select(one => one.Name));
        foreach ((string name, Task done) in asked)
            done.ContinueWith(_ => progress?.Done(name), TaskScheduler.Default);
        Task.WaitAll([.. asked.Select(one => one.Done)], progress?.Stop ?? default);
    }

    /// <summary>What every world runs whatever its steps: init, the batched args, the upload, playback, draw prep's three, the backdrop's two, and the fused runs.</summary>
    private static List<Wanted> Runtime(SpinePlan plan) =>
    [
        new(plan.Runtime.Init, 64, 1, "spine:init"),
        new(plan.Runtime.ArgsAll, SpinePlan.ArgsAllThreads, 1, "spine:args_all"),
        new(plan.Runtime.Upload, SpineUploadCodegen.ChunkWords, 1, "spine:upload"),
        new(plan.Playback, SpinePlan.PlaybackThreads, 1, "spine:playback"),
        new(plan.Runtime.PrepArgs, 1, 1, "spine:prep-args"),
        new(plan.Runtime.Prep, 64, 1, "spine:prep"),
        new(plan.Runtime.Sort, SpinePlan.SortThreads, 1, "spine:sort"),
        new(plan.Runtime.BackdropFirst, SpineBackdropCodegen.Side, SpineBackdropCodegen.Side, "spine:backdrop-first") { Images = SpineBackdropCodegen.Levels },
        new(plan.Runtime.BackdropDown, SpineBackdropCodegen.Side, SpineBackdropCodegen.Side, "spine:backdrop-down") { Images = SpineBackdropCodegen.Levels },
        .. plan.Fused.Select((run, k) => new Wanted(run.Shader, SpinePlan.PlaybackThreads, 1, $"spine:fused:{k}")),
    ];

    /// <summary>The world init pass (links, presence, GPU spawn cursor, scalar defaults).</summary>
    public ComputePipeline Init { get; }
    public ComputePipeline Carry => _carry ??= new Wanted(_plan.Runtime.Carry, 64, 1, "spine:carry").Make(_device);

    /// <summary>Every batched step's args, a thread each (SpineDispatch.Batched).</summary>
    public ComputePipeline ArgsAll { get; }
    public ComputePipeline Upload { get; }

    /// <summary>Structural playback, every phase in one workgroup.</summary>
    public ComputePipeline Playback { get; }

    /// <summary>Draw prep's own: its args, the prep and the sort.</summary>
    public (ComputePipeline Args, ComputePipeline Rows, ComputePipeline Sort) Prep { get; }

    /// <summary>The backdrop pyramid's: its first level from the target, and each level from the one above.</summary>
    public (ComputePipeline First, ComputePipeline Down) Backdrop { get; }

    /// <summary>Each fused run's pipeline, as <see cref="SpinePlan.Fused"/> lists the runs.</summary>
    public IReadOnlyList<ComputePipeline> Fused { get; }

    /// <summary>A compute pipeline a plan needs: its code, its workgroup and its name.</summary>
    private readonly record struct Wanted(CompiledShader Shader, int X, int Y, string Name)
    {
        /// <summary>The images it writes, bound as storage textures.</summary>
        public int Images { get; init; }

        public ComputePipeline Make(GraphicsDevice device) => SpinePipelineCache.Compute(device, Shader, new ComputePipelineCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            NumReadWriteStorageTextures = (uint)Images,
            NumUniformBuffers = 4, // slot 0 = SpineFrameData, slot 3 = XanaduLists (ListReach)
            ThreadCountX = (uint)X,
            ThreadCountY = (uint)Y,
            ThreadCountZ = 1,
        }, Name);
    }

    private Shader Load(CompiledShader shader, ShaderStage stage, string name)
    {
        DeviceLayer.Naming(name);
        return Shader.Create(_device, shader.Spirv, "main", new ShaderCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            Stage = stage,
            NumUniformBuffers = 4,
        });
    }

    private GraphicsPipeline Make(Shader vertexOrMesh, CompiledShader before, int geometry, FragmentShaderEntry fragment, Target target)
    {
        var colours = new ColorTargetDescription[Math.Max(1, fragment.Merges.Count)];
        for (int i = 0; i < colours.Length; i++)
            colours[i] = new ColorTargetDescription
            {
                Format = target.Colour,
                BlendState = SpineDrawStates.Blend(i < fragment.Merges.Count ? fragment.Merges[i].Blend : MergeBlend.Replace),
            };
        var info = new GraphicsPipelineCreateInfo
        {
            VertexShader = vertexOrMesh,
            FragmentShader = _fragments[fragment.Id],
            VertexInputState = VertexInputState.Empty,
            PrimitiveType = PrimitiveType.TriangleList,
            RasterizerState = RasterizerState.CCW_CullNone,
            MultisampleState = new MultisampleState { SampleCount = target.Samples },
            DepthStencilState = SpineDrawStates.Depth(target.Depth.HasValue, fragment.Opaque, fragment.Stencil),
            TargetInfo = new GraphicsPipelineTargetInfo
            {
                ColorTargetDescriptions = colours,
                HasDepthStencilTarget = target.Depth.HasValue,
                DepthStencilFormat = target.Depth ?? TextureFormat.D16Unorm,
            },
        };
        string name = $"spine:d2d3:{geometry}:{fragment.Name}";
        string blends = string.Join(',', fragment.Merges.Select(m => m.Blend));
        return SpinePipelineCache.Graphics(_device, info, $"{target.Colour}|{target.Samples}|{target.Depth}|{fragment.Opaque}|{fragment.Stencil}|{blends}",
            before.Spirv, fragment.Shader.Spirv, name);
    }

    public void Dispose()
    {
        ComputePipeline[] compute = [Init, ArgsAll, Upload, Playback, Prep.Args, Prep.Rows, Prep.Sort, Backdrop.First, Backdrop.Down, .. Fused, .. _compute.Values];
        foreach (ComputePipeline pipeline in compute)
            pipeline.Dispose();
        lock (_later)
            _ended = true;
        foreach ((string step, Lazy<ComputePipeline> later) in _later)
            if (later.IsValueCreated && !_compute.ContainsKey((step, false)))
                later.Value.Dispose();
        _carry?.Dispose();
        foreach ((GraphicsPipeline[] quads, GraphicsPipeline[] meshes) in _graphics.Values)
            foreach (GraphicsPipeline pipeline in quads.Concat(meshes))
                pipeline.Dispose();
        foreach (Shader shader in _corners.Values.Concat(_geometry.Values).Concat(_fragments.Values))
            shader.Dispose();
    }
}
