using Xanadu.Core.Theme;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Ecs.Ui.Tree;

/// <summary>A turning ring (<see cref="UiNode.Spinner"/>).</summary>
public sealed class Spinner(float size = UiMetrics.SpinnerSize, string? tip = null) : UiSpec(tip: tip)
{
    protected override UiNode Create(UiNode parent) => parent.Spinner(size);
}

/// <summary>A box its material draws into once compiled, a spinner until then (<see cref="UiNode.Deferred"/>).</summary>
public sealed class DeferredRect(CanvasMaterial material, float width, float height, string? tip = null) : UiSpec(tip: tip)
{
    protected override UiNode Create(UiNode parent) => parent.Deferred(material, new Vector2(width, height));
}
