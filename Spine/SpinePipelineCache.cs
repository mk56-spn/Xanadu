using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using MoonWorks.Graphics;
using Xanadu.Core.Diagnostics;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// Spine pipelines kept on disk, so only code the driver hasn't seen is built (<see cref="DeviceLayer.CacheNext"/>): a
/// file a pipeline, named by its SPIR-V and what else tells it apart, shared by every plan with the same step. The
/// device layer writes a pipeline's file again each time it is made, so a file's write time is when it was last used;
/// setting <see cref="Root"/> deletes the ones unused for <see cref="UnusedDays"/>.
/// </summary>
public static class SpinePipelineCache
{
    private const int UnusedDays = 14;

    /// <summary>What a compute pipeline's file is told apart by beside its SPIR-V.</summary>
    internal const string ComputeState = "compute";

    /// <summary>The folder; null keeps nothing.</summary>
    public static string? Root
    {
        get;
        set
        {
            field = value;
            if (value is null)
                return;
            Directory.CreateDirectory(value);
            Task.Run(() => Tidy(value));
        }
    }

    /// <summary>
    /// Makes what a world of <paramref name="plan"/> runs for that world to take (<see cref="SpineReady"/>): the driver
    /// builds it here, kept in <see cref="Root"/> when that is set. Any thread may, while another draws; a plan being
    /// built already is waited for.
    /// </summary>
    public static void Warm(GraphicsDevice device, SpinePlan plan) => Warmed.GetValue(plan, p => new Lazy<SpinePlan>(() =>
    {
        SpineReady.Keep(p, SpinePipelines.Ahead(device, p));
        return p;
    })).Value.ToString();

    /// <summary>Starts the driver's workers when a world of <paramref name="plan"/> needs a program it hasn't built: they take a while to be ready.</summary>
    public static void Expect(SpinePlan plan)
    {
        if (!SpinePipelines.Kept(plan))
            DeviceLayer.StartFarm();
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SpinePlan, Lazy<SpinePlan>> Warmed = [];

    /// <summary>Makes a compute pipeline from <paramref name="shader"/>, from disk when it was made before; timed in the launch trace.</summary>
    internal static ComputePipeline Compute(GraphicsDevice device, CompiledShader shader, in ComputePipelineCreateInfo info, string name)
    {
        string? file = File(ComputeState, shader.Spirv);
        if (file is not null)
            SpineAhead.Finish(file);
        return Compute(device, shader, info, file, name);
    }

    /// <summary>Has <paramref name="shader"/>'s pipeline built into <paramref name="file"/>, whatever its workgroup: only its SPIR-V tells the driver that.</summary>
    internal static void Build(GraphicsDevice device, CompiledShader shader, int images, string file, string name) =>
        Compute(device, shader, new ComputePipelineCreateInfo { Format = ShaderFormat.SPIRV, NumReadWriteStorageTextures = (uint)images, NumUniformBuffers = 4, ThreadCountX = 1, ThreadCountY = 1, ThreadCountZ = 1 }, file, name).Dispose();

    private static ComputePipeline Compute(GraphicsDevice device, CompiledShader shader, in ComputePipelineCreateInfo info, string? file, string name)
    {
        using LaunchTrace.Scope _ = LaunchTrace.Span("driver: compute pipeline " + name);
        DeviceLayer.Naming(name);
        if (file is not null)
            DeviceLayer.CacheNext(file);
        return ComputePipeline.Create(device, shader.Spirv, "main", info);
    }

    /// <summary>Makes a graphics pipeline, told apart on disk by <paramref name="state"/> and its look's SPIR-V.</summary>
    internal static GraphicsPipeline Graphics(GraphicsDevice device, in GraphicsPipelineCreateInfo info, string state, byte[] fragment, string name)
    {
        using LaunchTrace.Scope _ = LaunchTrace.Span("driver: graphics pipeline " + name);
        DeviceLayer.Naming(name);
        if (File(state, fragment) is { } file)
            DeviceLayer.CacheNext(file);
        return GraphicsPipeline.Create(device, info);
    }

    /// <summary>Where a pipeline is kept, told apart by <paramref name="state"/> and its SPIR-V; null when none are.</summary>
    internal static string? File(string state, byte[] spirv)
    {
        if (Root is not { } root || !DeviceLayer.CachesPipelines)
            return null;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(state));
        hash.AppendData(spirv);
        return Path.Combine(root, Convert.ToHexString(hash.GetHashAndReset())[..32] + ".bin");
    }

    private static void Tidy(string root)
    {
        DateTime oldest = DateTime.UtcNow.AddDays(-UnusedDays);
        try
        {
            foreach (FileInfo file in new DirectoryInfo(root).EnumerateFiles())
                if (file.LastWriteTimeUtc < oldest)
                    file.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"spine pipeline cache: {e.Message}");
        }
    }
}
