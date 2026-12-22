using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Debug;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Ui.Systems.Groups;

/// <summary>Runs the F1 frame rate, the F3 GPU world, ECS and system metrics and the F4 UI overlays.</summary>
public sealed class DebugSystemGroup : SystemGroup, IDisposable
{
    private readonly UiDebugOverlayGroup _uiOverlay;

    public DebugSystemGroup(
        IRectCanvas canvas,
        Handle parentCanvas,
        IOverlayToggleSource toggle,
        EntityStore store,
        SystemRoot systems,
        IFpsSource fps,
        IOverlayPageSource? paging = null,
        IKeyboardState? keyboard = null,
        IPointerInputSource? pointer = null) : base("Debug")
    {
        Add(new DebugPressedOverlaySystem(
            toggle,
            store,
            systems,
            fps,
            paging,
            gpuMemory: HostPlatform.GpuMemory,
            phases: HostPlatform.FramePhases,
            gpuWorld: HostPlatform.GpuWorld));
        Add(new FpsCounterSystem(new KeyOverlayToggleSource(DebugKeys.FrameRate, keyboard), store, fps));
        _uiOverlay = UiDebugOverlayGroup.Attach(
            this,
            canvas,
            parentCanvas,
            new KeyOverlayToggleSource(DebugKeys.UiTree, keyboard),
            pointer: pointer);
    }

    public void Dispose()
    {
        _uiOverlay.Dispose();
    }
}
