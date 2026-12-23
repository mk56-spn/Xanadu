using System;
using System.Collections.Generic;
using System.Linq;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using XSlang.Compiler;
using BlendFactor = MoonWorks.Graphics.BlendFactor;
using BlendOp = MoonWorks.Graphics.BlendOp;
using Shader = MoonWorks.Graphics.Shader;

using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// Builds and caches compute pipelines for Doll 1 steps and graphics pipelines for Doll 2 + Doll 3 pairs,
/// keeping uniform descriptor layouts across every pipeline in a DGC <c>PipelineSet</c>.
/// </summary>
internal sealed class SpinePipelines : IDisposable
{
    private readonly record struct GraphicsKey(int GeometryId, int FragmentId, TextureFormat Format, SampleCount Samples, bool HasDepth, bool DepthOnly);

    private readonly GraphicsDevice _device;
    private readonly SpinePlan _plan;
    private readonly Dictionary<string, Doll1Step> _steps;
    private readonly Dictionary<string, ComputePipeline> _compute = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Shader> _geometryShaders = [];
    private readonly Dictionary<int, Shader> _fragmentShaders = [];
    private readonly Dictionary<int, Shader> _cornerShaders = [];
    private readonly Dictionary<GraphicsKey, GraphicsPipeline> _graphics = [];
    private ComputePipeline? _carry;

    public SpinePipelines(GraphicsDevice device, SpinePlan plan)
    {
        _device = device;
        _plan = plan;
        _steps = plan.Doll1Steps.ToDictionary(s => s.Name, StringComparer.Ordinal);

        // Build frame-0 compute pipelines in parallel across TP workers (Vulkan compute pipeline creation and DeviceLayer naming/caching are thread-local);
        // individual Doll 1 steps (bypassed when fused) and Carry build lazily on first dispatch.
        ComputePipeline? init = null, argsAll = null, upload = null, playback = null;
        var fused = new ComputePipeline[plan.Fused.Count];
        System.Threading.Tasks.Parallel.For(0, 4 + plan.Fused.Count, i =>
        {
            switch (i)
            {
                case 0: init = Compute(plan.Runtime.Init, 64, 1, "spine:init"); break;
                case 1: argsAll = Compute(plan.Runtime.ArgsAll, SpinePlan.ArgsAllThreads, 1, "spine:args_all"); break;
                case 2: upload = Compute(plan.Runtime.Upload, SpineUploadCodegen.ChunkWords, 1, "spine:upload"); break;
                case 3: playback = Compute(plan.Playback, SpinePlan.PlaybackThreads, 1, "spine:playback"); break;
                default:
                    int k = i - 4;
                    fused[k] = Compute(plan.Fused[k].Shader, SpinePlan.PlaybackThreads, 1, $"spine:fused:{k}");
                    break;
            }
        });
        Init = init!;
        ArgsAll = argsAll!;
        Upload = upload!;
        Playback = playback!;
        Fused = fused;

        foreach (GeometryShaderEntry geom in plan.Shaders.Geometry)
        {
            _geometryShaders[geom.Id] = Shader.Create(_device, geom.Shader.Spirv, "main", new ShaderCreateInfo
            {
                Format = ShaderFormat.SPIRV,
                Stage = ShaderStage.Vertex, // device_layer promotes MeshEXT SPIR-V to VK_SHADER_STAGE_MESH_BIT_EXT
                NumUniformBuffers = 4,
            });
        }

        foreach (CornerShaderEntry corner in plan.Shaders.Corners)
        {
            DeviceLayer.Naming($"spine:d2c:{corner.Name}");
            _cornerShaders[corner.Source] = Shader.Create(_device, corner.Shader.Spirv, "main", new ShaderCreateInfo
            {
                Format = ShaderFormat.SPIRV,
                Stage = ShaderStage.Vertex,
                NumUniformBuffers = 4,
            });
        }

        foreach (FragmentShaderEntry frag in plan.Shaders.Fragments)
        {
            _fragmentShaders[frag.Id] = Shader.Create(_device, frag.Shader.Spirv, "main", new ShaderCreateInfo
            {
                Format = ShaderFormat.SPIRV,
                Stage = ShaderStage.Fragment,
                NumUniformBuffers = 4,
            });
        }
    }

    public ComputePipeline GetCompute(string stepName)
    {
        if (_compute.TryGetValue(stepName, out ComputePipeline? cached))
            return cached;
        return _compute[stepName] = Step(_steps[stepName]);
    }

    /// <summary>The step's args entry: writes its indirect dispatch for the round.</summary>
    public ComputePipeline GetArgs(string stepName)
    {
        string key = ArgsKey(stepName);
        if (_compute.TryGetValue(key, out ComputePipeline? cached))
            return cached;
        return _compute[key] = Args(_steps[stepName]);
    }

    /// <summary>
    /// Makes the pipelines of every step a frame dispatches by itself, many at once: not the fused ones, nor the listing
    /// and the watch only an IDE asks for. The driver takes about a tenth of a second for each it hasn't kept.
    /// </summary>
    public void MakeSteps()
    {
        HashSet<int> fused = [.. _plan.Fused.SelectMany(run => Enumerable.Range(run.Start, run.Count))];
        var wanted = new List<(string Key, Func<ComputePipeline> Make)>();
        for (int at = 0; at < _plan.Doll1Steps.Count; at++)
        {
            Doll1Step step = _plan.Doll1Steps[at];
            if (fused.Contains(at) || SpineWorldList.IsStep(step.Name) || SpineWatch.IsStep(step.Name))
                continue;
            wanted.Add((step.Name, () => Step(step)));
            if (step.Args is not null && !step.Batched)
                wanted.Add((ArgsKey(step.Name), () => Args(step)));
        }
        wanted.RemoveAll(w => _compute.ContainsKey(w.Key));
        var made = new ComputePipeline[wanted.Count];
        // A few cores are left to the thread that draws meanwhile.
        var most = new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount * 3 / 4) };
        System.Threading.Tasks.Parallel.For(0, made.Length, most, i => made[i] = wanted[i].Make());
        for (int i = 0; i < made.Length; i++)
            _compute[wanted[i].Key] = made[i];
    }

    private ComputePipeline Step(Doll1Step step) => Compute(step.Shader, step.GroupSizeX, step.GroupSizeY, $"spine:d1:{step.Name}");

    private ComputePipeline Args(Doll1Step step) => Compute(step.Args!, 1, 1, $"spine:args:{step.Name}");

    /// <summary>The world init pass (links, presence, GPU spawn cursor, scalar defaults).</summary>
    public ComputePipeline Init { get; }
    public ComputePipeline Carry => _carry ??= Compute(_plan.Runtime.Carry, 64, 1, "spine:carry");

    /// <summary>Every batched step's args, a thread each (SpineDispatch.Batched).</summary>
    public ComputePipeline ArgsAll { get; }
    public ComputePipeline Upload { get; }

    /// <summary>Structural playback, every phase in one workgroup.</summary>
    public ComputePipeline Playback { get; }

    /// <summary>Each fused run's pipeline, as <see cref="SpinePlan.Fused"/> lists the runs.</summary>
    public IReadOnlyList<ComputePipeline> Fused { get; }

    private static string ArgsKey(string stepName) => "args:" + stepName;

    private ComputePipeline Compute(Xanadu.Slang.CompiledShader shader, int x, int y, string name) =>
        SpinePipelineCache.Compute(_device, shader, new ComputePipelineCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            NumUniformBuffers = 4, // slot 0 = SpineFrameData, slot 3 = XanaduLists (ListReach)
            ThreadCountX = (uint)x,
            ThreadCountY = (uint)y,
            ThreadCountZ = 1,
        }, name);

    public Shader GetGeometryShader(int geometryId) => _geometryShaders[geometryId];

    public Shader GetFragmentShader(int fragmentId) => _fragmentShaders[fragmentId];

    /// <summary>A corner system's vertex stage by its vertex source (1 and up; 0 is the quad, which DrawPrep owns).</summary>
    public Shader GetCornerShader(int source) => _cornerShaders[source];

    public GraphicsPipeline GetOrCreateGraphics(
        Shader vertexOrMeshShader,
        int geometryId,
        FragmentShaderEntry fragment,
        TextureFormat colorFormat,
        SampleCount samples,
        TextureFormat? depthFormat,
        bool depthOnly = false)
    {
        var key = new GraphicsKey(geometryId, fragment.Id, colorFormat, samples, depthFormat.HasValue, depthOnly);
        if (_graphics.TryGetValue(key, out GraphicsPipeline? cached))
            return cached;

        ColorTargetDescription[] colorTargets;
        if (depthOnly)
        {
            colorTargets = [];
        }
        else
        {
            int targetCount = Math.Max(1, fragment.Merges.Count);
            colorTargets = new ColorTargetDescription[targetCount];
            for (int i = 0; i < targetCount; i++)
            {
                MergeBlend blend = i < fragment.Merges.Count ? fragment.Merges[i].Blend : MergeBlend.Replace;
                colorTargets[i] = new ColorTargetDescription
                {
                    Format = colorFormat,
                    BlendState = BlendStateOf(blend),
                };
            }
        }

        var info = new GraphicsPipelineCreateInfo
        {
            VertexShader = vertexOrMeshShader,
            FragmentShader = _fragmentShaders[fragment.Id],
            VertexInputState = VertexInputState.Empty,
            PrimitiveType = PrimitiveType.TriangleList,
            RasterizerState = RasterizerState.CCW_CullNone,
            MultisampleState = new MultisampleState { SampleCount = samples },
            DepthStencilState = DepthStencilOf(depthFormat.HasValue, fragment.Opaque || depthOnly, fragment.Stencil),
            TargetInfo = new GraphicsPipelineTargetInfo
            {
                ColorTargetDescriptions = colorTargets,
                HasDepthStencilTarget = depthFormat.HasValue,
                DepthStencilFormat = depthFormat ?? TextureFormat.D16Unorm,
            },
        };

        string name = $"spine:d2d3:{geometryId}:{fragment.Name}{(depthOnly ? ":depth" : "")}";
        GraphicsPipeline created = SpinePipelineCache.Graphics(_device, info, $"{name}|{colorFormat}|{samples}|{depthFormat}", fragment.Shader.Spirv, name);
        _graphics[key] = created;
        return created;
    }

    private static DepthStencilState DepthStencilOf(bool hasDepth, bool writeDepth, SpineStencilMode stencil)
    {
        if (!hasDepth && stencil == SpineStencilMode.None)
            return DepthStencilState.Disable;

        var ds = new DepthStencilState
        {
            EnableDepthTest = hasDepth,
            EnableDepthWrite = hasDepth && writeDepth,
            CompareOp = CompareOp.LessOrEqual,
            EnableStencilTest = stencil != SpineStencilMode.None,
            CompareMask = 0xFF,
            WriteMask = 0xFF,
        };

        if (stencil == SpineStencilMode.Volume)
        {
            ds.FrontStencilState = new StencilOpState { CompareOp = CompareOp.Always, PassOp = StencilOp.IncrementAndWrap, FailOp = StencilOp.Keep, DepthFailOp = StencilOp.Keep };
            ds.BackStencilState = new StencilOpState { CompareOp = CompareOp.Always, PassOp = StencilOp.DecrementAndWrap, FailOp = StencilOp.Keep, DepthFailOp = StencilOp.Keep };
        }
        else if (stencil == SpineStencilMode.Equal)
        {
            var st = new StencilOpState { CompareOp = CompareOp.Equal, PassOp = StencilOp.Keep, FailOp = StencilOp.Keep, DepthFailOp = StencilOp.Keep };
            ds.FrontStencilState = st;
            ds.BackStencilState = st;
        }
        else if (stencil == SpineStencilMode.NotEqual)
        {
            var st = new StencilOpState { CompareOp = CompareOp.NotEqual, PassOp = StencilOp.Keep, FailOp = StencilOp.Keep, DepthFailOp = StencilOp.Keep };
            ds.FrontStencilState = st;
            ds.BackStencilState = st;
        }
        else if (stencil == SpineStencilMode.Clear)
        {
            var st = new StencilOpState { CompareOp = CompareOp.Always, PassOp = StencilOp.Zero, FailOp = StencilOp.Zero, DepthFailOp = StencilOp.Zero };
            ds.FrontStencilState = st;
            ds.BackStencilState = st;
        }
        return ds;
    }

    /// <summary>A look's colour is straight for Mix and Add: its alpha scales the colour, and goes into the target's own alpha
    /// unscaled. MoonWorks' states scale the alpha by itself too.</summary>
    private static ColorTargetBlendState BlendStateOf(MergeBlend blend) => blend switch
    {
        MergeBlend.Mix => ColorTargetBlendState.NonPremultipliedAlphaBlend with { SrcAlphaBlendFactor = BlendFactor.One },
        MergeBlend.Premultiplied => ColorTargetBlendState.PremultipliedAlphaBlend,
        MergeBlend.Add => ColorTargetBlendState.Additive with { SrcAlphaBlendFactor = BlendFactor.One },
        MergeBlend.Multiply => new ColorTargetBlendState
        {
            EnableBlend = true,
            SrcColorBlendFactor = BlendFactor.DstColor,
            DstColorBlendFactor = BlendFactor.Zero,
            ColorBlendOp = BlendOp.Add,
            SrcAlphaBlendFactor = BlendFactor.One,
            DstAlphaBlendFactor = BlendFactor.OneMinusSrcAlpha,
            AlphaBlendOp = BlendOp.Add,
        },
        MergeBlend.Max => new ColorTargetBlendState
        {
            EnableBlend = true,
            SrcColorBlendFactor = BlendFactor.One,
            DstColorBlendFactor = BlendFactor.One,
            ColorBlendOp = BlendOp.Max,
            SrcAlphaBlendFactor = BlendFactor.One,
            DstAlphaBlendFactor = BlendFactor.One,
            AlphaBlendOp = BlendOp.Max,
        },
        _ => ColorTargetBlendState.Opaque,
    };

    public void Dispose()
    {
        foreach (ComputePipeline p in _compute.Values) p.Dispose();
        Init.Dispose();
        _carry?.Dispose();
        ArgsAll.Dispose();
        Upload.Dispose();
        Playback.Dispose();
        foreach (ComputePipeline f in Fused) f.Dispose();
        foreach (GraphicsPipeline g in _graphics.Values) g.Dispose();
        foreach (Shader s in _geometryShaders.Values) s.Dispose();
        foreach (Shader s in _fragmentShaders.Values) s.Dispose();
        foreach (Shader s in _cornerShaders.Values) s.Dispose();
        _compute.Clear();
        _graphics.Clear();
        _geometryShaders.Clear();
        _fragmentShaders.Clear();
        _cornerShaders.Clear();
    }
}
