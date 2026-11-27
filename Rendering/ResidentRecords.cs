using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering;

/// <summary>A row's paint state as the canvas stack reads it (<c>rowPaints</c>): theme, state, hover and press starts.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuPaint
{
    public uint Theme, State;
    public float HoverAt, PressAt;

    public static GpuPaint Of(in ResidentPaint p) => new() { Theme = p.Theme, State = p.State, HoverAt = p.HoverAt, PressAt = p.PressAt };

    /// <summary>The default theme at rest.</summary>
    public static GpuPaint Rest => Of(ResidentPaint.Rest(0));
}

/// <summary>One drawn slot in draw order (the canvas stack's <c>TreeEntry</c>): which slot, where its primitives land in its piece, its run slots, its piece and its tree.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuResidentEntry
{
    public uint Slot, Out, SlotBase, Piece, Tree, Pad0, Pad1, Pad2;
}

/// <summary>
/// A run of a resident tree's draw order the frame treats as one: a
/// <b>segment</b> of plain items sharing a z, drawn from the GPU records, or a
/// <b>foreign</b> item the CPU places itself (one with a material, shaded runs,
/// children, mounts or particles).
/// </summary>
internal sealed class ResidentPiece
{
    public required HostResidentTree Tree;
    public bool Foreign;
    public int Z;

    /// <summary>A segment's range in <see cref="HostResidentTree.Sorted"/>; a foreign piece's slot.</summary>
    public int Start, Count, Slot;

    public int Index;
    public uint Primitives;

    /// <summary>A segment's draws: each a start and count within the piece and its first texture in the tree's run textures.</summary>
    public readonly List<(uint Start, uint Count, int FirstTexture)> Runs = [];

    /// <summary>This frame's place in the job's output, depth and pre-pass list.</summary>
    public uint OutBase, DepthBase, OpaqueBase;
}
