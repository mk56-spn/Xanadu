using Xanadu.Rendering;
using Xanadu.Ui.Systems;

namespace Xanadu.Host;

/// <summary>What the debug overlays read from the host: video memory and frame phases (F1, F3) and the GPU world (F3's GPU tab).</summary>
internal static class HostDebugSources
{
    public static void Install(VulkanMemoryBudget gpuMemory, HostFramePhases phases, CanvasRenderer renderer)
    {
        HostPlatform.GpuMemory = gpuMemory;
        HostPlatform.FramePhases = phases;
        HostFramePhases.Current = phases;
        HostPlatform.GpuWorld = renderer.Viewer;
    }
}
