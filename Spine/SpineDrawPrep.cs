using System;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;
using Shader = MoonWorks.Graphics.Shader;

using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// GPU-driven draw preparation (Docs/xslang/spine.md §1): owns the DGC command streams and runs the plan's
/// generated prep and sort passes (<see cref="SpineRuntimeShaders"/>), which walk live entities aiming at a pass's
/// target, bucket opaque and ordered draws, split Pass Epochs and put the ordered stream in draw order.
/// </summary>
internal sealed class SpineDrawPrep : IDisposable
{
    // Matches DeviceLayer's DGC STRIDE = 32 bytes (SpineDrawCmd).
    internal const uint DrawCommandBytes = 32;

    private readonly ComputePipeline _prepArgsPipeline;
    private readonly ComputePipeline _prepPipeline;
    private readonly ComputePipeline _sortPipeline;
    private readonly uint _prepArgsOffset;

    public SpineDrawPrep(GraphicsDevice device, SpinePlan plan)
    {
        _prepArgsPipeline = Compute(device, plan.Runtime.PrepArgs, 1, "spine:prep-args");
        _prepPipeline = Compute(device, plan.Runtime.Prep, 64, "spine:prep");
        _prepArgsOffset = (uint)(plan.PrepArgsIndex * SpinePlan.ArgsStride);
        _sortPipeline = Compute(device, plan.Runtime.Sort, SpinePlan.SortThreads, "spine:sort");
        QuadVertex = Shader.Create(device, plan.Runtime.QuadVertex.Spirv, "main", new ShaderCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            Stage = ShaderStage.Vertex,
            NumUniformBuffers = 4,
        });

        BufferUsageFlags flags = BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite | BufferUsageFlags.Indirect;
        QuadCommands = Buffer.Create<byte>(device, flags, 4 * SpinePlan.MaxDraws * DrawCommandBytes);
        MeshCommands = Buffer.Create<byte>(device, flags, 2 * SpinePlan.MaxGeometry * DrawCommandBytes);
        Counts = Buffer.Create<uint>(device, flags, 4);
    }

    public Shader QuadVertex { get; }

    /// <summary>
    /// The quad and corner pairs' draws: the opaque stream prep fills, the ordered one, a <see cref="SpinePlan.MaxDraws"/>
    /// each, then the two sorted end to end, what the pass draws (<see cref="DrawnQuadsOffset"/>, counted in count 3).
    /// </summary>
    public Buffer QuadCommands { get; }

    /// <summary>The mesh pairs' commands, a pair each: the opaque ones, the ordered ones right after (count 2 is both).</summary>
    public Buffer MeshCommands { get; }

    public Buffer Counts { get; }

    public const ulong OrderedQuadsOffset = SpinePlan.MaxDraws * DrawCommandBytes;
    public const ulong DrawnQuadsOffset = 2 * SpinePlan.MaxDraws * DrawCommandBytes;

    /// <summary>Where the ordered mesh commands start: past the plan's opaque ones.</summary>
    public static ulong OrderedMeshesOffset(SpinePlan plan) => (ulong)plan.Shaders.Geometry.Count * DrawCommandBytes;

    /// <summary>
    /// Empties the streams, then prep over its query's rows (the GPU writes how many into <paramref name="args"/>) and the
    /// ordered sort, for the target and epoch in <paramref name="frame"/>.
    /// </summary>
    public unsafe void Dispatch<TFrame>(CommandBuffer cmd, in TFrame frame, ReadOnlySpan<byte> bda, Buffer args) where TFrame : unmanaged
    {
        // What drew last reads the streams prep-args empties: everything before it finishes first.
        DeviceLayer.Barrier(cmd);
        Run(cmd, _prepArgsPipeline, frame, bda, 1u);
        DeviceLayer.ComputeBarrier(cmd);
        Run(cmd, _prepPipeline, frame, bda, 0u, args, _prepArgsOffset);
        DeviceLayer.ComputeBarrier(cmd);
        Run(cmd, _sortPipeline, frame, bda, 2u);
        DeviceLayer.Barrier(cmd);
    }

    private static unsafe void Run<TFrame>(CommandBuffer cmd, ComputePipeline pipeline, in TFrame frame, ReadOnlySpan<byte> bda, uint groups,
        Buffer? args = null, uint argsOffset = 0) where TFrame : unmanaged
    {
        ComputePass pass = cmd.BeginComputePass([], []);
        pass.BindComputePipeline(pipeline);
        cmd.PushComputeUniformData(frame, slot: 0);
        fixed (byte* p = bda)
            cmd.PushComputeUniformData(p, (uint)bda.Length, ListReach.Slot);
        if (args is not null)
            pass.DispatchIndirect(args, argsOffset);
        else
            pass.Dispatch(groups, 1, 1);
        cmd.EndComputePass(pass);
    }

    private static ComputePipeline Compute(GraphicsDevice device, CompiledShader shader, int threads, string name)
    {
        DeviceLayer.Naming(name);
        return ComputePipeline.Create(device, shader.Spirv, "main", new ComputePipelineCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            NumUniformBuffers = 4,
            ThreadCountX = (uint)threads,
            ThreadCountY = 1,
            ThreadCountZ = 1,
        });
    }

    public void Dispose()
    {
        Counts.Dispose();
        MeshCommands.Dispose();
        QuadCommands.Dispose();
        QuadVertex.Dispose();
        _sortPipeline.Dispose();
        _prepPipeline.Dispose();
        _prepArgsPipeline.Dispose();
    }
}
