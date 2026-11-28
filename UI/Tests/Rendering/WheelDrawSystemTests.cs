using System.Collections.Generic;
using Friflo.Engine.ECS;
using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Tests.Support;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Rendering;

namespace Xanadu.Ui.Tests.Rendering;

[TestFixture]
public sealed class WheelDrawSystemTests : EcsSystemTest
{
    private static readonly Color Blue = Palette.Primary;
    private static readonly Color Yellow = Palette.Accent;

    private RecordingWheelCanvas _canvas = null!;

    protected override void OnEcsSetUp()
    {
        _canvas = new RecordingWheelCanvas();
        Root.Add(new WheelDrawSystem(_canvas));
    }

    private Entity AddWheel(int selected) =>
        Store.CreateEntity(
            new Rectangle(new Rect2(-100, -100, 200, 200)),
            new Drawable(0),
            default(VisualItem),
            new UiWheel
            {
                Selected = selected,
                Hover = -1,
                Labels = new[] { "↑", "↗", "→", "↘", "↓", "↙", "←", "↖" },
                HubRadius = 0.28f,
                StartAngle = UiWheelGeometry.DefaultStartAngle,
                Gap = 0.04f,
            },
            Tags.Get<Dirty>());

    private static float MaxRadius(Vector2[] points)
    {
        float max = 0;
        foreach (Vector2 point in points)
            max = Math.Max(max, point.Length());
        return max;
    }

    private sealed class RecordingWheelCanvas : IRectCanvas
    {
        public int Clears { get; private set; }

        public List<WedgeCall> Polygons { get; } = new();

        public List<Vector2> Circles { get; } = new();

        public List<TextCall> Texts { get; } = new();

        public void SetVisible(Handle canvas, bool visible) { }

        public void SetTransform(Handle canvas, Transform2D transform) { }

        public void Clear(Handle canvas) => Clears++;

        public void DrawRect(Handle canvas, Rect2 bounds, Color color) { }

        public void DrawCircle(Handle canvas, Vector2 center, float radius, Color color) =>
            Circles.Add(center);

        public void DrawPolygon(
            Handle canvas,
            ReadOnlySpan<Vector2> points,
            Color color) =>
            Polygons.Add(new WedgeCall(points.ToArray(), color));

        public void DrawLine(
            Handle canvas,
            Vector2 from,
            Vector2 to,
            Color color,
            float width) { }

        public void DrawText(Handle canvas, Rect2 bounds, string text, Color color) =>
            Texts.Add(new TextCall(bounds, text, color));

        public void DrawTextStyled(
            Handle canvas,
            Rect2 bounds,
            string text,
            Color color,
            int fontSize) =>
            Texts.Add(new TextCall(bounds, text, color));

        public void DrawTextLeft(Handle canvas, Rect2 bounds, string text, Color color) { }

        public void DrawTextRight(Handle canvas, Rect2 bounds, string text, Color color) { }

        public readonly record struct WedgeCall(Vector2[] Points, Color Color);

        public readonly record struct TextCall(Rect2 Bounds, string Text, Color Color);
    }
}
