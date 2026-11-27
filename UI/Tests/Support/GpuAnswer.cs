using Friflo.Engine.ECS;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Tests.Support;

/// <summary>
/// Stands for the GPU in a headless test: what the canvas stack's hit test would report (Docs/render-graph.md "UI
/// layout and hits on the GPU"). A test says what the pointer is over instead of placing rects for it to be found in.
/// </summary>
public static class GpuAnswer
{
    /// <summary>The pointer at <paramref name="at"/> is over <paramref name="target"/> (default: over nothing that takes input).</summary>
    public static void Over(EntityStore store, Vector2 at, Entity target = default) =>
        UiPointerEntity.Aim(UiPointerEntity.Of(store), target, at);
}
