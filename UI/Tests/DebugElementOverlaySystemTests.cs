using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using NUnit.Framework;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class DebugElementOverlaySystemTests
{

    private sealed class ScriptedToggle : IOverlayToggleSource
    {
        public bool Pressed;
        public bool IsTogglePressed() => Pressed;
    }

    private sealed class RecordingCanvas : IRectCanvas
    {
        public bool Visible { get; private set; }
        public List<Rect2> Rects { get; } = new();
        public List<Color> Colors { get; } = new();
        public List<(Vector2 Center, float Radius)> Circles { get; } = new();
        public List<string> Texts { get; } = new();
        public void SetVisible(Handle canvas, bool visible) => Visible = visible;
        public void SetTransform(Handle canvas, Transform2D transform) { }
        public void Clear(Handle canvas) { }
        public void DrawRect(Handle canvas, Rect2 bounds, Color color)
        {
            Rects.Add(bounds);
            Colors.Add(color);
        }
        public void DrawCircle(Handle canvas, Vector2 center, float radius, Color color) =>
            Circles.Add((center, radius));
        public void DrawCircleOutline(
            Handle canvas,
            Vector2 center,
            float radius,
            Color color,
            float width,
            int segments = 40) =>
            Circles.Add((center, radius));
        public void DrawLine(Handle canvas, Vector2 from, Vector2 to, Color color, float width) { }
        public void DrawText(Handle canvas, Rect2 bounds, string text, Color color) { }
        public void DrawTextLeft(Handle canvas, Rect2 bounds, string text, Color color) => Texts.Add(text);
        public void DrawTextRight(Handle canvas, Rect2 bounds, string text, Color color) { }
    }
}
