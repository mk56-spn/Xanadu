namespace Xanadu.Slang;

/// <summary>
/// Passes the GPU picks and sizes: <c>next.run(warm, cool);</c> on a <c>Commands</c> block (xanadu.store). Whatever a pass
/// before it wrote into the block runs here, each command one of <paramref name="Passes"/> (0 the first named) over the
/// workgroups it gives; the CPU never learns which. It runs through the device layer's generated commands
/// (Rendering/DeviceLayer.cs), so the passes share one binding layout, and the values and lists of the set.
/// </summary>
/// <param name="Commands">The block's list (its place in <see cref="StackBuild.Buffers"/>): how many run, three spare
/// uints, then each command's <c>{ pass, x, y, z }</c>.</param>
/// <param name="Passes">The stack's own <c>[Pass]</c>es it picks between, by their places, in the order named.</param>
public sealed record BuildPicked(int Index, int Commands, int[] Passes) : BuildStep(Index)
{
    /// <summary>The block type whose <c>run</c> this is.</summary>
    public const string Block = "Commands";

    /// <summary>The most passes one set picks between (the device layer's execution set).</summary>
    public const int MostPasses = 8;

    /// <summary>The uints before the first command: how many run, then three spare (so commands start 16 bytes in).</summary>
    public const int Header = 4;

    /// <summary>The uints one command takes: which pass, then its x, y and z workgroups.</summary>
    public const int Stride = 4;
}
