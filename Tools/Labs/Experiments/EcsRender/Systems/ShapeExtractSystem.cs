using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Labs.Experiments.EcsRender.Systems;

/// <summary>One instance per shape on the stage.</summary>
internal sealed class ShapeExtractSystem(DrawList list) : QuerySystem<Position, UiRotation, Drawable, FillColor, Shape>
{
    protected override void OnUpdate()
    {
        Vector2 stage = list.Stage;
        foreach (var (placed, turns, depths, tints, shapes, entities) in Query.Chunks)
        {
            Span<Position> place = placed.Span;
            Span<UiRotation> turn = turns.Span;
            Span<Drawable> depth = depths.Span;
            Span<FillColor> tint = tints.Span;
            Span<Shape> shape = shapes.Span;
            list.Reserve(entities.Length);
            for (int i = 0; i < entities.Length; i++)
            {
                Vector2 at = place[i].Value, size = shape[i].Size;
                // Turned any way, a shape stays inside a circle through its corners.
                float reach = MathF.Max(size.X, size.Y) * 0.7072f + 1;
                if (at.X + reach < 0 || at.Y + reach < 0 || at.X - reach > stage.X || at.Y - reach > stage.Y)
                {
                    list.Culled++;
                    continue;
                }

                Color c = tint[i].Value;
                list.Add(depth[i].ZIndex, DrawList.NoPage, new DrawInstance
                {
                    Box = new Vector4(at.X, at.Y, size.X, size.Y),
                    Colour = new Vector4(c.R, c.G, c.B, c.A),
                    Look = new Vector4(turn[i].Radians, (float)shape[i].Kind, shape[i].Edge, 0),
                });
            }
        }
    }
}
