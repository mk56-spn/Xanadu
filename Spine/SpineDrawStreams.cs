using System;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// What draw prep fills and a pass draws (Docs/xslang/spine.md §1): the quad and corner pairs' streams, a command and a
/// list of meshlets a mesh pair, and the counts. The streams and the meshlet lists grow: the draw sort keeps the most
/// each took, past what it holds too, and once one is three quarters full the next frame's is made bigger. Only a
/// frame that takes far more than any before it draws short, until the bigger one is in.
/// </summary>
internal sealed class SpineDrawStreams : IDisposable
{
    // Matches DeviceLayer's DGC STRIDE = 32 bytes (SpineDrawCmd).
    internal const uint DrawCommandBytes = 32;

    /// <summary>The most a stream grows to: a pass draws both in one generated draw, which takes 2^20 commands.</summary>
    private const int MostDraws = 1 << 19;

    /// <summary>The most meshlets one mesh pair's list grows to: the workgroups one mesh draw takes.</summary>
    private const int MostMeshlets = ushort.MaxValue;

    private const BufferUsageFlags Usage = BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite | BufferUsageFlags.Indirect;

    private readonly GraphicsDevice _device;
    private readonly SpineRetire _retire;
    private readonly int _meshPairs;
    private uint _drawPeak, _meshletPeak;

    public SpineDrawStreams(GraphicsDevice device, SpinePlan plan, SpineRetire retire)
    {
        (_device, _retire, _meshPairs) = (device, retire, plan.Shaders.Geometry.Count);
        QuadCommands = MakeQuads(Draws);
        MeshletRecords = MakeMeshlets(Meshlets);
        MeshCommands = SpineAlloc.Buffer(device, "spine:mesh-commands", "the mesh command streams", 2 * SpinePlan.MaxGeometry * DrawCommandBytes, Usage);
        Counts = SpineAlloc.Buffer(device, "spine:draw-counts", "the draw counts", 16, Usage);
    }

    /// <summary>The draws each stream holds now.</summary>
    public int Draws { get; private set; } = SpinePlan.FirstDraws;

    /// <summary>The meshlets each mesh pair's list holds now.</summary>
    public int Meshlets { get; private set; } = SpinePlan.FirstMeshlets;

    /// <summary>
    /// The quad and corner pairs' draws: the opaque stream prep fills, the ordered one, <see cref="Draws"/> each, then
    /// the two sorted end to end, what the pass draws (<see cref="DrawnQuadsOffset"/>, counted in count 3).
    /// </summary>
    public Buffer QuadCommands { get; private set; }

    /// <summary>Each mesh pair's meshlets, <see cref="Meshlets"/> a pair: an entity and which of its parts.</summary>
    public Buffer MeshletRecords { get; private set; }

    /// <summary>The mesh pairs' commands, a pair each: the opaque ones, the ordered ones right after (count 2 is both).</summary>
    public Buffer MeshCommands { get; }

    public Buffer Counts { get; }

    public ulong OrderedQuadsOffset => (ulong)Draws * DrawCommandBytes;
    public ulong DrawnQuadsOffset => 2UL * (ulong)Draws * DrawCommandBytes;

    /// <summary>Where the ordered mesh commands start: past the plan's opaque ones.</summary>
    public ulong OrderedMeshesOffset => (ulong)_meshPairs * DrawCommandBytes;

    /// <summary>Takes in the most a finished frame's world has drawn (<see cref="SpineWorldLayout.DrawPeakWord"/>).</summary>
    public void Took(uint draws, uint meshlets) => (_drawPeak, _meshletPeak) = (draws, meshlets);

    /// <summary>Makes whichever is nearly full bigger, before a frame reads their addresses. What they held was last frame's.</summary>
    public void Grow()
    {
        if (Next(Draws, _drawPeak, MostDraws, "draws in one stream of a target") is { } draws)
        {
            _retire.Defer(QuadCommands);
            (Draws, QuadCommands) = (draws, MakeQuads(draws));
        }
        if (Next(Meshlets, _meshletPeak, MostMeshlets, "meshlets by one look over one meshlet system") is { } meshlets)
        {
            _retire.Defer(MeshletRecords);
            (Meshlets, MeshletRecords) = (meshlets, MakeMeshlets(meshlets));
        }
    }

    /// <summary>The size that leaves a quarter of itself free over <paramref name="peak"/>, or null while the current one does.</summary>
    private static int? Next(int now, uint peak, int most, string what)
    {
        if (peak > most)
            throw SpineWorldFullException.TooMany(what, peak, most);
        if (now == most || peak <= now / 4 * 3)
            return null;
        return (int)Math.Min(SpineGrow.NextPowerOfTwo((peak * 4L + 2) / 3), most);
    }

    private Buffer MakeQuads(int draws) => SpineAlloc.Buffer(_device, "spine:quad-commands", $"the draw command streams, {draws} draws each",
        checked((uint)(SpinePlan.QuadCommandRecords(draws) * DrawCommandBytes)), Usage);

    private Buffer MakeMeshlets(int meshlets) => SpineAlloc.Buffer(_device, "spine:meshlets", $"the meshlet lists, {meshlets} each",
        checked((uint)(8L * meshlets * Math.Max(1, _meshPairs))), SpineGrow.StorageUsage);

    public void Dispose()
    {
        Counts.Dispose();
        MeshCommands.Dispose();
        MeshletRecords.Dispose();
        QuadCommands.Dispose();
    }
}
