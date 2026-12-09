using System.Linq;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Shader = MoonWorks.Graphics.Shader;
using Xanadu.Spine.Device;

namespace Xanadu.Rendering;

/// <summary>An effect's graph pipelines, made from its compile: its compute passes and its draws' stages.</summary>
internal static class EffectCompute
{
    /// <summary>SDL_GPU's cap on read-write storage buffers, and on read-write storage textures, per compute pipeline.</summary>
    public const uint MaxReadWrite = 8;

    /// <summary>
    /// Creates a compute pipeline that fails loudly when SDL_GPU's read-write binding limits are exceeded or creation fails.
    /// </summary>
    public static ComputePipeline CreatePipeline(GraphicsDevice device, ReadOnlySpan<byte> spirv, string name, in ComputePipelineCreateInfo info)
    {
        if (info.NumReadWriteStorageBuffers > MaxReadWrite)
            throw new InvalidOperationException(
                $"Compute pipeline '{name}' binds {info.NumReadWriteStorageBuffers} read-write storage buffers; SDL_GPU allows {MaxReadWrite}.");
        if (info.NumReadWriteStorageTextures > MaxReadWrite)
            throw new InvalidOperationException(
                $"Compute pipeline '{name}' binds {info.NumReadWriteStorageTextures} read-write storage textures; SDL_GPU allows {MaxReadWrite}.");
        DeviceLayer.Naming(name);
        using var _ = Xanadu.Core.Diagnostics.LaunchTrace.Span($"driver: compute pipeline {name}");
        return ComputePipeline.Create(device, spirv, "main", info)
            ?? throw new InvalidOperationException($"Compute pipeline '{name}' could not be created (see the SDL error logged above).");
    }

    /// <summary>
    /// A graph's passes: the globals (and kept state) read-only, the images then the buffers each touches read-write; a
    /// pixel pass reads the canvas (two samplers) and the images it samples, and its threads are its tile.
    /// </summary>
    /// <param name="cache">The effect's folder in the pipeline cache on disk; null keeps nothing.</param>
    public static ComputePipeline?[] Passes(GraphicsDevice device, CompiledShader compiled, string? cache = null)
    {
        if (compiled.Build is not { } build)
            return [];
        // The driver builds each pipeline on its own: side by side, since a stack like world has dozens at seconds each.
        var made = new ComputePipeline?[build.Passes.Count()];
        System.Threading.Tasks.Parallel.For(0, made.Length, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = PipelineThreads }, p =>
        {
            CompiledPass pass = build.Passes[p];
            if (pass.Drawn is not null)
                return;
            DeviceLayer.CacheNext(cache is null ? null : System.IO.Path.Combine(cache, PipelineDiskCache.FileName($"pass-{p}-{pass.Name}")));
            made[p] = CreatePipeline(device, pass.Shader.Spirv, $"build pass {pass.Name}", new ComputePipelineCreateInfo
            {
                Format = ShaderFormat.SPIRV,
                NumSamplers = pass.Tile is null ? 0u : (uint)(SlangShaders.PixelSamplers + pass.Sampled.Length),
                NumReadonlyStorageBuffers = (uint)pass.Shader.StorageBuffers,
                NumReadWriteStorageTextures = (uint)pass.Images.Length,
                NumUniformBuffers = Uniforms(build, p),
                ThreadCountX = (uint)(pass.Tile?.Width ?? pass.Threads), ThreadCountY = (uint)(pass.Tile?.Height ?? 1), ThreadCountZ = 1,
            });
        });
        return made;
    }

    /// <summary>Pipelines one stack builds at once.</summary>
    private static readonly int PipelineThreads = Math.Max(2, Environment.ProcessorCount / 2);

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

    private static Shader Stage(GraphicsDevice device, CompiledShader stage, ShaderStage kind, int images = 0)
    {
        using var _ = Xanadu.Core.Diagnostics.LaunchTrace.Span($"driver: {kind} shader module");
        return Shader.Create(device, stage.Spirv, "main", new ShaderCreateInfo
    {
        Format = ShaderFormat.SPIRV,
        Stage = kind,
        NumSamplers = (uint)stage.Samplers.Length,
        NumStorageTextures = (uint)images,
        NumStorageBuffers = (uint)stage.StorageBuffers,
        NumUniformBuffers = stage.UniformBuffers,
    });
    }
}
