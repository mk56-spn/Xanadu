using System.Linq;
using MoonWorks.Graphics;
using Xanadu.Rendering.Compute;
using Xanadu.Slang;
using Shader = MoonWorks.Graphics.Shader;

namespace Xanadu.Rendering;

/// <summary>An effect's graph pipelines, made from its compile: its compute passes and its draws' stages.</summary>
internal static class EffectCompute
{
    /// <summary>
    /// A graph's passes: the globals (and kept state) read-only, the images then the buffers each touches read-write; a
    /// pixel pass reads the canvas (two samplers) and the images it samples, and its threads are its tile.
    /// </summary>
    public static ComputePipeline?[] Passes(GraphicsDevice device, CompiledShader compiled) => compiled.Build is { } build
        ? [.. build.Passes.Select((pass, p) => pass.Drawn is not null ? null : ComputePipelines.Create(device, pass.Shader.Spirv, $"build pass {pass.Name}", new ComputePipelineCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            NumSamplers = pass.Tile is null ? 0u : (uint)(SlangShaders.PixelSamplers + pass.Sampled.Length),
            NumReadonlyStorageBuffers = (uint)pass.Shader.StorageBuffers,
            NumReadWriteStorageTextures = (uint)pass.Images.Length,
            NumReadWriteStorageBuffers = pass.Shader.Reached ? 0u : (uint)pass.Buffers.Length,
            NumUniformBuffers = Uniforms(build, p),
            ThreadCountX = (uint)(pass.Tile?.Width ?? pass.Threads), ThreadCountY = (uint)(pass.Tile?.Height ?? 1), ThreadCountZ = 1,
        }))]
        : [];

    /// <summary>
    /// The uniform buffers pass <paramref name="p"/> is made with: its own, or for passes the GPU picks between, the most of
    /// any pass in a set with it, so the set shares one binding layout.
    /// </summary>
    public static uint Uniforms(CompiledBuild build, int p)
    {
        uint most = Math.Max(1, build.Passes[p].Shader.UniformBuffers);
        foreach (int[] set in build.Shape.PickedSets)
            if (Array.IndexOf(set, p) >= 0)
                foreach (int q in set)
                    most = Math.Max(most, build.Passes[q].Shader.UniformBuffers);
        return most;
    }

    /// <summary>A graph's draws' vertex and fragment stages, by their places among its passes; null for a compute pass.</summary>
    public static (Shader Vertex, Shader Fragment)?[] Draws(GraphicsDevice device, CompiledShader compiled) => compiled.Build is { } build
        ? [.. build.Passes.Select(pass => pass.Drawn is { } drawn ? ((Shader, Shader)?)(Stage(device, drawn.Vertex, ShaderStage.Vertex), Stage(device, drawn.Fragment, ShaderStage.Fragment, drawn.Reads.Length)) : null)]
        : [];

    private static Shader Stage(GraphicsDevice device, CompiledShader stage, ShaderStage kind, int images = 0) => Shader.Create(device, stage.Spirv, "main", new ShaderCreateInfo
    {
        Format = ShaderFormat.SPIRV,
        Stage = kind,
        NumSamplers = (uint)stage.Samplers.Length,
        NumStorageTextures = (uint)images,
        NumStorageBuffers = (uint)stage.StorageBuffers,
        NumUniformBuffers = stage.UniformBuffers,
    });
}
