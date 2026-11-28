using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using NUnit.Framework;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Rendering;

namespace Xanadu.Ui.Tests.Rendering;

[TestFixture]
public sealed class GradientDrawSystemTests
{

    private sealed class RecordingCanvas : IRectCanvas
    {
        public List<(Rect2 Bounds, Color Start, Color End, bool Horizontal)> Ramps { get; } = new();

        public void DrawGradientRect(Handle canvas, Rect2 bounds, Color start, Color end, bool horizontal) =>
            Ramps.Add((bounds, start, end, horizontal));

        public void SetVisible(Handle canvas, bool visible) { }
        public void SetTransform(Handle canvas, Transform2D transform) { }
        public void Clear(Handle canvas) { }

        public void DrawRect(Handle canvas, Rect2 bounds, Color color) { }

        public void DrawLine(Handle canvas, Vector2 from, Vector2 to, Color color, float width) { }
        public void DrawText(Handle canvas, Rect2 bounds, string text, Color color) { }
        public void DrawTextLeft(Handle canvas, Rect2 bounds, string text, Color color) { }
        public void DrawTextRight(Handle canvas, Rect2 bounds, string text, Color color) { }
    }
}
