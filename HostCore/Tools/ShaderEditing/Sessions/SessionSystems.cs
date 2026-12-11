using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Rendering;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Every open shader editor's systems, the tool's session and the docs' slots alike (Docs/shader-ide-ecs.md),
/// in frame order. The host steps them after the UI's frame, so they see this frame's presses and the boxes the
/// GPU laid out.
/// </summary>
internal sealed class SessionSystems : SystemRoot
{
    public SessionSystems(EntityStore store, CanvasRenderer renderer, MoonWorks.Input.Inputs inputs) : base(store, "Shader sessions")
    {
        Add(new SlotSessionSystem(store, renderer));
        Add(new ViewInputSystem(inputs));
        Add(new SessionRunSystem(inputs));
        Add(new ViewDrawSystem());
        Add(new PreviewSystem(inputs));
        Add(new CompareSystem(renderer));
        Add(new ShotSystem(renderer));
        Add(new DataSaveSystem());
        Add(new CompileSystem());
        Add(new ChromeSystem());
    }
}
