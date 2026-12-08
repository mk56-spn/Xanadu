using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using XSlang.Compiler;
using BlendFactor = MoonWorks.Graphics.BlendFactor;
using BlendOp = MoonWorks.Graphics.BlendOp;
using Shader = MoonWorks.Graphics.Shader;

namespace Xanadu.Rendering.Spine;

/// <summary>
/// Builds and caches compute pipelines for Doll 1 steps and graphics pipelines for Doll 2 + Doll 3 pairs,
/// keeping uniform descriptor layouts across every pipeline in a DGC <c>PipelineSet</c>.
/// </summary>
internal sealed class SpinePipelines : IDisposable
{
    private readonly record struct GraphicsKey(int GeometryId, int FragmentId, TextureFormat Format, SampleCount Samples, bool HasDepth);

    private readonly GraphicsDevice _device;
    private readonly Dictionary<string, ComputePipeline> _compute = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Shader> _geometryShaders = [];
    private readonly Dictionary<int, Shader> _fragmentShaders = [];
    private readonly Dictionary<GraphicsKey, GraphicsPipeline> _graphics = [];

    public SpinePipelines(GraphicsDevice device, SpinePlan plan)
    {
        _device = device;
        foreach (Doll1Step step in plan.Doll1Steps)
        {
            var info = new ComputePipelineCreateInfo
            {
                Format = ShaderFormat.SPIRV,
                NumUniformBuffers = 4, // slot 0 = SpineFrameData, slot 3 = XanaduLists (ListReach)
                ThreadCountX = (uint)step.GroupSizeX,
                ThreadCountY = (uint)step.GroupSizeY,
                ThreadCountZ = 1,
            };
            DeviceLayer.Naming($"spine:d1:{step.Name}");
            _compute[step.Name] = ComputePipeline.Create(_device, step.Shader.Spirv, "main", info);
        }

        foreach (GeometryShaderEntry geom in plan.Shaders.Geometry)
        {
            _geometryShaders[geom.Id] = Shader.Create(_device, geom.Shader.Spirv, "main", new ShaderCreateInfo
            {
                Format = ShaderFormat.SPIRV,
                Stage = ShaderStage.Vertex, // device_layer promotes MeshEXT SPIR-V to VK_SHADER_STAGE_MESH_BIT_EXT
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

    public ComputePipeline GetCompute(string stepName) => _compute[stepName];

    public Shader GetGeometryShader(int geometryId) => _geometryShaders[geometryId];

    public Shader GetFragmentShader(int fragmentId) => _fragmentShaders[fragmentId];

    public GraphicsPipeline GetOrCreateGraphics(
        Shader vertexOrMeshShader,
        int geometryId,
        FragmentShaderEntry fragment,
        TextureFormat colorFormat,
        SampleCount samples,
        TextureFormat? depthFormat)
    {
        var key = new GraphicsKey(geometryId, fragment.Id, colorFormat, samples, depthFormat.HasValue);
        if (_graphics.TryGetValue(key, out GraphicsPipeline? cached))
            return cached;

        int targetCount = Math.Max(1, fragment.Merges.Count);
        var colorTargets = new ColorTargetDescription[targetCount];
        for (int i = 0; i < targetCount; i++)
        {
            MergeBlend blend = i < fragment.Merges.Count ? fragment.Merges[i].Blend : MergeBlend.Replace;
            colorTargets[i] = new ColorTargetDescription
            {
                Format = colorFormat,
                BlendState = BlendStateOf(blend),
            };
        }

        var info = new GraphicsPipelineCreateInfo
        {
            VertexShader = vertexOrMeshShader,
            FragmentShader = _fragmentShaders[fragment.Id],
            VertexInputState = VertexInputState.Empty,
            PrimitiveType = PrimitiveType.TriangleList,
            RasterizerState = RasterizerState.CCW_CullNone,
            MultisampleState = new MultisampleState { SampleCount = samples },
            DepthStencilState = depthFormat.HasValue
                ? new DepthStencilState { EnableDepthTest = true, EnableDepthWrite = fragment.Opaque, CompareOp = CompareOp.LessOrEqual }
                : DepthStencilState.Disable,
            TargetInfo = new GraphicsPipelineTargetInfo
            {
                ColorTargetDescriptions = colorTargets,
                HasDepthStencilTarget = depthFormat.HasValue,
                DepthStencilFormat = depthFormat ?? TextureFormat.D16Unorm,
            },
        };

        DeviceLayer.Naming($"spine:d2d3:{geometryId}:{fragment.Name}");
        GraphicsPipeline created = GraphicsPipeline.Create(_device, info);
        _graphics[key] = created;
        return created;
    }

    private static ColorTargetBlendState BlendStateOf(MergeBlend blend) => blend switch
    {
        MergeBlend.Mix => ColorTargetBlendState.NonPremultipliedAlphaBlend,
        MergeBlend.Premultiplied => ColorTargetBlendState.PremultipliedAlphaBlend,
        MergeBlend.Add => ColorTargetBlendState.Additive,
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
        foreach (GraphicsPipeline g in _graphics.Values) g.Dispose();
        foreach (Shader s in _geometryShaders.Values) s.Dispose();
        foreach (Shader s in _fragmentShaders.Values) s.Dispose();
        _compute.Clear();
        _graphics.Clear();
        _geometryShaders.Clear();
        _fragmentShaders.Clear();
    }
}
