using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Systems.Layout;
using Xanadu.Ui.Systems.Rendering;

namespace Xanadu.Ui.Systems.Groups;

/// <summary>
/// What the UI asks of layout before it goes up: wrapped labels' heights, and the values easing to new ones (pills gliding after picks among them). Layout
/// itself is the GPU's (Assets/Shaders/Engine/canvas/layout.slang); where things draw is kept there by <see cref="UiCanvasMount"/>.
/// </summary>
public sealed class InitializationSystemGroup : SystemGroup
{
    public InitializationSystemGroup() : base("Initialization")
    {
        Add(new TextWrapSystem());
        Add(new PillGlideSystem());
        Add(new UiAnimationSystem());
        Add(new UiClipSystem());
    }
}
