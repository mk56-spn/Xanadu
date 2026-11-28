using System.Collections.Generic;
using Friflo.Engine.ECS;
using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Tests.Support;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Rendering;

namespace Xanadu.Ui.Tests.Rendering;

[TestFixture]
public sealed class RectDrawSystemTests : EcsSystemTest
{
    private RecordingRectCanvas _canvas = null!;

    protected override void OnEcsSetUp()
    {
        _canvas = new RecordingRectCanvas();
        Root.Add(new RectDrawSystem(_canvas));
    }

    [Test]
    public void ZeroSizedRectIsNotDrawn()
    {
        Entity entity = AddRect(new Rect2(0, 0, 0, 10));

        Frame();

        Assert.That(_canvas.Draws, Is.Empty);
        Assert.That(entity.Tags.Has<Dirty>(), Is.True);
    }

    private Entity AddRect(Rect2 bounds) => AddRect(bounds, Colors.White);

    private Entity AddRect(Rect2 bounds, Color color) =>
        Store.CreateEntity(
            new Rectangle(bounds),
            new Drawable(0),
            default(VisualItem),
            new FillColor(color),
            Tags.Get<Dirty>());

    private sealed class RecordingRectCanvas : IRectCanvas
    {
        public List<Handle> Clears { get; } = new();

        public List<DrawCall> Draws { get; } = new();

        public List<Vector2[]> Polygons { get; } = new();

        public List<TextCall> TextDraws { get; } = new();

        public void SetVisible(Handle canvas, bool visible) { }

        public void SetTransform(Handle canvas, Transform2D transform) { }

        public void Clear(Handle canvas) => Clears.Add(canvas);

        public void DrawRect(Handle canvas, Rect2 bounds, Color color) =>
            Draws.Add(new DrawCall(canvas, bounds, color));

        public void DrawLine(Handle canvas, Vector2 from, Vector2 to, Color color, float width) { }

        public void DrawPolygon(Handle canvas, ReadOnlySpan<Vector2> points, Color color) =>
            Polygons.Add(points.ToArray());

        public void DrawText(Handle canvas, Rect2 bounds, string text, Color color) =>
            TextDraws.Add(new TextCall(canvas, bounds, text, color));

        public void DrawTextLeft(Handle canvas, Rect2 bounds, string text, Color color) { }

        public void DrawTextRight(Handle canvas, Rect2 bounds, string text, Color color) { }

        public readonly record struct DrawCall(Handle Canvas, Rect2 Bounds, Color Color);

        public readonly record struct TextCall(Handle Canvas, Rect2 Bounds, string Text, Color Color);
    }
}
