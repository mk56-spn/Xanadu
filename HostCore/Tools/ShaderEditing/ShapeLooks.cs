using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>How a shape on the preview looks to <see cref="PreviewHandles"/>: its outline, and its grips' looks.</summary>
internal static class ShapeLooks
{
    /// <summary>Whether a shape can be pressed and moved: it has a size and a move handle.</summary>
    public static bool Movable(ChainHandles shape) => shape.HasExtent && shape.Handles.Exists(handle => handle.Kind == HandleKind.Move);

    /// <summary>The placement handles are squares, the shape's own dots.</summary>
    public static void Look(Entity grip, HandleKind kind)
    {
        bool square = kind is HandleKind.Move or HandleKind.Scale, dot = !square;
        if (grip.Tags.Has<GripSquare>() != square)
        {
            if (square) grip.AddTag<GripSquare>(); else grip.RemoveTag<GripSquare>();
        }

        if (grip.Tags.Has<GripDot>() != dot)
        {
            if (dot) grip.AddTag<GripDot>(); else grip.RemoveTag<GripDot>();
        }
    }

    /// <summary>The shape's edge as placed: a ring for one sized by a radius, else its box.</summary>
    public static Vector2[] Outline(ChainHandles shape)
    {
        Vector2 e = shape.Extent;
        bool round = shape.Handles.Exists(handle => handle.Kind == HandleKind.Radius);
        const int Segments = 48;
        Vector2[] local = round
            ? [.. Enumerable.Range(0, Segments).Select(i => e.X * new Vector2(MathF.Cos(i * MathF.Tau / Segments), MathF.Sin(i * MathF.Tau / Segments)))]
            : [new(-e.X, -e.Y), new(e.X, -e.Y), new(e.X, e.Y), new(-e.X, e.Y)];
        return [.. local.Select(shape.Placement.Apply)];
    }
}
