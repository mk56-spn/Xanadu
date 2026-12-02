using System.Numerics;
using Xanadu.Rendering.Frame;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;
using Rect = MoonWorks.Graphics.Rect;

namespace Xanadu.Rendering.Passes;

/// <summary>Per-frame inputs crossing from the C# renderer into the render graph.</summary>
internal readonly record struct GraphFrameIn(long Number, float Time, float Dt, int StepCount);

/// <summary>What <see cref="DrawPass"/> needs to know about a step's graph without touching <see cref="Xanadu.Slang.GraphPlan"/>.</summary>
internal readonly record struct GraphStepState(bool BreaksPass, bool ReadsScreen);

/// <summary>One finished <c>[Reported]</c> buffer drained out of the render graph to the C# host.</summary>
internal delegate void GraphReportHandler(CanvasMaterial material, BuildBuffer buffer, ReadOnlySpan<byte> bytes, long frame);

/// <summary>Geometry helper kept inside the graph boundary.</summary>
internal static class GraphBounds
{
    /// <summary>The pixels a quad covers on a target <paramref name="targetWidth"/> × <paramref name="targetHeight"/>, within the clip; null when none.</summary>
    public static (int X, int Y, int Width, int Height)? BoxOf(RestFrame rest, Rect clip, uint targetWidth, uint targetHeight)
    {
        Vector2 a = rest.Corner, b = a + rest.XAxis, c = a + rest.YAxis, d = b + rest.YAxis;
        Vector2 low = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
        Vector2 high = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        int x0 = Math.Max((int)MathF.Floor(low.X), Math.Max(clip.X, 0));
        int y0 = Math.Max((int)MathF.Floor(low.Y), Math.Max(clip.Y, 0));
        int x1 = Math.Min((int)MathF.Ceiling(high.X), Math.Min(clip.X + clip.W, (int)targetWidth));
        int y1 = Math.Min((int)MathF.Ceiling(high.Y), Math.Min(clip.Y + clip.H, (int)targetHeight));
        return x1 > x0 && y1 > y0 ? (x0, y0, x1 - x0, y1 - y0) : null;
    }
}
