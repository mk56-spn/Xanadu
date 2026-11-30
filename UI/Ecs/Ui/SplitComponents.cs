using Friflo.Engine.ECS;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// A bar between two siblings of a stack that drags the size of one of them along the stack: the one before it, or the
/// one after with <see cref="ResizesNext"/>. The sized sibling keeps at least <see cref="Min"/>, the stack's growing
/// siblings at least <see cref="Rest"/> between them; pulled under half of <see cref="Min"/> the sibling folds away
/// (hidden) when <see cref="Folds"/>, and pulling out again brings it back. A double press puts <see cref="Default"/>
/// back. Lit while the pointer is over it or holds it. Its owner hears <see cref="SplitMoved"/> when it is let go.
/// </summary>
public struct UiSplit(float min, float rest, float @default, bool folds) : IComponent
{
    public float Min = min;
    public float Rest = rest;
    public float Default = @default;
    public bool Folds = folds;
}

/// <summary>The split sizes the sibling after it, not the one before.</summary>
public struct ResizesNext : ITag;

/// <summary>A split was let go, or put back by a double press: the size it left its sibling, and whether that is folded away.</summary>
public readonly record struct SplitMoved(float Size, bool Folded);
