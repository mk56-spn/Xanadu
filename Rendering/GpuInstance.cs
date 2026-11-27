using System.Runtime.InteropServices;

namespace Xanadu.Rendering;

/// <summary>One recording drawn this frame, as the expand stage reads it: <c>Placing</c> in the canvas stack (Assets/Shaders/Engine/canvas), 112 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuInstance
{
    /// <summary>The transform's x and y axes.</summary>
    public Vector4 Basis;

    /// <summary>The transform's origin, its scale (for radii and strokes), unused.</summary>
    public Vector4 Origin;

    public Vector4 Tint;

    /// <summary>Pixels: min x, y, max x, y.</summary>
    public Vector4 Clip;

    public uint PoolStart, Count, OutStart, SlotBase;
    public uint Flags, OpaqueBase, Unused, DepthBase;

    /// <summary>What its paints resolve with: its node's theme and state, or the default theme at rest.</summary>
    public GpuPaint Paint;

    /// <summary>
    /// The box its recording was drawn against and the box it shows in (min x, y, max x, y), both in its own space: the
    /// GPU moves and stretches its primitives by the difference (<c>CanvasAnchor</c>). The CPU's instances leave both zero.
    /// </summary>
    public Vector4 Drawn, Box;
}
