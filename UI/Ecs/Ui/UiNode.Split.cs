using Friflo.Engine.ECS;
using Xanadu.Core;

namespace Xanadu.Ui.Ecs.Ui;

public readonly partial struct UiNode
{
    /// <summary>How thick a split's bar is across the stack.</summary>
    public const float SplitThickness = 6;

    /// <summary>
    /// A split bar (<see cref="UiSplit"/>) as the next child of this stack, dragging the size of the child before it
    /// (after it, with <paramref name="next"/>) along the stack. That child should have a fixed size on the stack's
    /// axis; the split sets it. <paramref name="default"/> is what a double press puts back.
    /// </summary>
    public UiNode Split(float min, float rest, float @default, bool next = false, bool folds = false)
    {
        if (IsNull)
            return this;

        bool across = _entity.GetComponent<UiContainer>().Direction == StackDirection.Horizontal;
        UiNode bar = Rect(UiRole.EdgeSubtle).Stretch().Input().With(new UiSplit(min, rest, @default, folds));
        bar = across ? bar.Width(SplitThickness) : bar.Height(SplitThickness);
        if (next)
            bar.Tag<ResizesNext>();
        return bar;
    }
}
