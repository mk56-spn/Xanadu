namespace Xanadu.Slang;

/// <summary>
/// Passes the GPU picks and sizes: <c>next.run(warm, cool);</c> on a <c>Commands</c> block (xanadu.store). Whatever a pass
/// before it wrote into the block runs here, each command one of <paramref name="Passes"/> (0 the first named) over the
/// workgroups it gives; the CPU never learns which. It runs through the device layer's generated commands
/// (Spine/Device/DeviceLayer.cs), so the passes share one binding layout, and the values and lists of the set.
/// </summary>
/// <param name="Commands">The block's list (its place in <see cref="StackBuild.Buffers"/>): how many run, three spare
/// uints, then each 8-uint command (<c>{ pass, x, y, z, … }</c> or <c>{ pass, vertices, instances, firstVertex, firstInstance, … }</c>).</param>
/// <param name="Passes">The stack's own passes it picks between, by their places, in the order named.</param>
/// <param name="Targets">For picked <c>[Draw]</c>/<c>[MeshDraw]</c> runs, the colour targets (or <c>[BuildDraw.Frame]</c>); null for compute/pixels.</param>
/// <param name="Depth">For picked draws, optional explicit <c>[Depth]</c> target (-1 for pooled depth).</param>
public sealed record BuildPicked(int Index, int Commands, int[] Passes, int[]? Targets = null, int Depth = -1) : BuildStep(Index)
{
    /// <summary>The block type whose <c>run</c> this is.</summary>
    public const string Block = "Commands";

    /// <summary>The most passes one set picks between (the device layer's execution set).</summary>
    public const int MostPasses = 32;

    /// <summary>The uints before the first command: how many run, then three spare (so commands start 16 bytes in).</summary>
    public const int Header = 4;

    /// <summary>The uints one command takes (32 bytes): pipeline index, then dispatch/mesh/draw indirect args.</summary>
    public const int Stride = 8;

    public bool IsDraw => Targets is not null;

    public bool Exits => Targets is [BuildDraw.Frame];
}
