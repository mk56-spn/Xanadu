using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Tests.Support;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Rendering;

namespace Xanadu.Ui.Tests.Rendering;

[TestFixture]
public sealed class TextDrawSystemTests : EcsSystemTest
{
    private RecordingCanvas _canvas = null!;

    protected override void OnEcsSetUp()
    {
        _canvas = new RecordingCanvas();
        Root.Add(new TextDrawSystem(_canvas));
    }

    [Test]
    public void EmptyTextIsSkipped()
    {
        Entity entity = AddText("");

        Frame();

        Assert.That(_canvas.Draws, Is.Empty);
        Assert.That(entity.Tags.Has<Dirty>(), Is.True);
    }

    private Entity AddText(string text) =>
        Store.CreateEntity(
            new Text(text),
            new Rectangle(new Rect2(-20, -10, 40, 20)),
            new Drawable(0),
            default(VisualItem),
            Tags.Get<Dirty>());

    private sealed class RecordingCanvas : IRectCanvas
    {
        public List<DrawCall> Draws { get; } = new();

        public void SetVisible(Handle canvas, bool visible) { }

        public void SetTransform(Handle canvas, Transform2D transform) { }

        public void Clear(Handle canvas) { }

        public void DrawRect(Handle canvas, Rect2 bounds, Color color) { }

        public void DrawLine(Handle canvas, Vector2 from, Vector2 to, Color color, float width) { }

        public void DrawText(Handle canvas, Rect2 bounds, string text, Color color) =>
            Draws.Add(new DrawCall(canvas, bounds, text, color));

        public void DrawTextStyled(
            Handle canvas,
            Rect2 bounds,
            string text,
            Color color,
            int fontSize) =>
            Draws.Add(new DrawCall(canvas, bounds, text, color, fontSize));

        public void DrawTextStyledLeft(
            Handle canvas,
            Rect2 bounds,
            string text,
            Color color,
            int fontSize) =>
            Draws.Add(new DrawCall(
                canvas,
                bounds,
                text,
                color,
                fontSize,
                TextAlign.Left));

        public void DrawTextStyledRight(
            Handle canvas,
            Rect2 bounds,
            string text,
            Color color,
            int fontSize) =>
            Draws.Add(new DrawCall(
                canvas,
                bounds,
                text,
                color,
                fontSize,
                TextAlign.Right));

        public void DrawTextWeighted(
            Handle canvas,
            Rect2 bounds,
            string text,
            Color color,
            int fontSize,
            TextAlign align,
            bool bold) =>
            Draws.Add(new DrawCall(canvas, bounds, text, color, fontSize, align, bold));

        public void DrawTextLeft(Handle canvas, Rect2 bounds, string text, Color color) { }

        public void DrawTextRight(Handle canvas, Rect2 bounds, string text, Color color) { }

        public readonly record struct DrawCall(
            Handle Canvas,
            Rect2 Bounds,
            string Text,
            Color Color,
            int FontSize = 0,
            TextAlign? Align = null,
            bool Bold = false);
    }
}
