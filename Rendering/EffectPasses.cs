using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Xanadu.Spine;
using Xanadu.Spine.Device;

namespace Xanadu.Rendering;

/// <summary>
/// A graph's compute passes, by the places it declares them. What every frame runs is made before the effect is; a pass
/// only some frames run (under a <c>when</c>) waits its turn behind everything else the driver has to build
/// (<see cref="SpineAhead.Later"/>), and a frame that runs it sooner makes it.
/// </summary>
internal sealed class EffectPasses : IDisposable
{
    /// <summary>A graph without passes, or a plain draw.</summary>
    public static readonly EffectPasses None = new();

    /// <summary>Pipelines one stack builds at once.</summary>
    private static readonly int AtOnce = Math.Max(2, Environment.ProcessorCount / 2);

    private readonly Lazy<ComputePipeline>?[] _made = [];
    private readonly Lock _ending = new();
    private bool _ended;

    private EffectPasses()
    {
    }

    /// <param name="cache">The effect's folder in the pipeline cache on disk; null keeps nothing.</param>
    public EffectPasses(GraphicsDevice device, CompiledBuild build, string? cache)
    {
        _made = [.. build.Passes.Select((pass, p) => pass.Drawn is null ? new Lazy<ComputePipeline>(() => Make(device, build, p, cache)) : null)];
        IReadOnlySet<int> now = build.Shape.EveryFrame;
        // The driver builds each pipeline on its own: side by side, since a stack like world has dozens at seconds each.
        Parallel.ForEach(now.Where(p => _made[p] is not null), new ParallelOptions { MaxDegreeOfParallelism = AtOnce }, p => _ = _made[p]!.Value);
        foreach (int p in Enumerable.Range(0, _made.Length).Where(p => _made[p] is not null && !now.Contains(p)))
            SpineAhead.Later(() => MakeUnlessEnded(_made[p]!));
    }

    /// <summary>The pass at <paramref name="p"/>, which must be a compute pass.</summary>
    public ComputePipeline this[int p] => _made[p]!.Value;

    private void MakeUnlessEnded(Lazy<ComputePipeline> pass)
    {
        lock (_ending)
            if (!_ended)
                _ = pass.Value;
    }

    /// <summary>
    /// The globals (and kept state) read-only, the images then the buffers each touches read-write; a pixel pass reads the
    /// canvas (two samplers) and the images it samples, and its threads are its tile.
    /// </summary>
    private static ComputePipeline Make(GraphicsDevice device, CompiledBuild build, int p, string? cache)
    {
        CompiledPass pass = build.Passes[p];
        DeviceLayer.CacheNext(cache is null ? null : Path.Combine(cache, PipelineDiskCache.FileName($"pass-{p}-{pass.Name}")));
        return EffectCompute.CreatePipeline(device, pass.Shader.Spirv, $"build pass {pass.Name}", new ComputePipelineCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            NumSamplers = pass.Tile is null ? 0u : (uint)(SlangShaders.PixelSamplers + pass.Sampled.Length),
            NumReadonlyStorageBuffers = (uint)pass.Shader.StorageBuffers,
            NumReadWriteStorageTextures = (uint)pass.Images.Length,
            NumUniformBuffers = EffectCompute.Uniforms(build, p),
            ThreadCountX = (uint)(pass.Tile?.Width ?? pass.Threads), ThreadCountY = (uint)(pass.Tile?.Height ?? 1), ThreadCountZ = 1,
        });
    }

    public void Dispose()
    {
        lock (_ending)
            _ended = true;
        foreach (Lazy<ComputePipeline>? pass in _made)
            if (pass is { IsValueCreated: true })
                pass.Value.Dispose();
    }
}
