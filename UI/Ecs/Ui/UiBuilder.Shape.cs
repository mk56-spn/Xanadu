using Friflo.Engine.ECS;
using Xanadu.Core;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Ecs.Ui;

public sealed partial class UiBuilder
{
    /// <summary>
    /// Creates a polygon or polyline drawable. Points are relative to
    /// <paramref name="position"/>, which is also the pivot for
    /// <paramref name="rotation"/>; with neither, artwork authored in
    /// screen coordinates can be used as is.
    /// </summary>
    public Entity ShapeEntity(
        Vector2[] points,
        Color fill,
        Color stroke = default,
        float strokeWidth = 0,
        bool closed = true,
        Vector2? position = null,
        float rotation = 0)
    {
        RequireLayer();

        Vector2 min = points[0];
        Vector2 max = points[0];
        foreach (Vector2 point in points)
        {
            min = min.Min(point);
            max = max.Max(point);
        }

        CreateEntityBatch batch = BeginEntity(position ?? Vector2.Zero, new Rect2(min, max - min), Tags.Get<Dirty>())
            .Add(new UiShape(points, fill, stroke, strokeWidth, closed));
        if (rotation != 0)
            batch.Add(new UiRotation(rotation));

        Entity shape = batch.CreateEntity();
        AddChild(_current, shape);
        return shape;
    }
}
