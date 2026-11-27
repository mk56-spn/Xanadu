using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Systems.Layout;
using Xanadu.Ui.Systems.Rendering;

namespace Xanadu.Ui.Systems.Groups;

/// <summary>Resolves container layout, anchors and the pills that glide after picks. Where things draw is kept on the GPU by <see cref="UiCanvasMount"/>.</summary>
public sealed class InitializationSystemGroup : SystemGroup
{
    public InitializationSystemGroup() : base("Initialization")
    {
        Add(new ContainerLayoutSystem());
        Add(new UiAnchorSystem());
        Add(new PillGlideSystem());
    }
}
