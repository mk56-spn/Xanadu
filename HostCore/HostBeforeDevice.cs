using System.Runtime.InteropServices;
using Xanadu.Rendering;

namespace Xanadu.Host;

/// <summary>What has to be in place before SDL makes the graphics device: the component budget checked, our Vulkan layers and the late-tick log.</summary>
internal static class HostBeforeDevice
{
    public static void Install()
    {
        // Before anything is made: a process over the component budget gives entities the wrong components.
        Xanadu.Core.EcsBudget.Check();
        GpuTimes.Install();
        DeviceLayer.Install();
        DriverCachesOff();
        HostLateTickLog.Install();
    }

    [DllImport("libc", EntryPoint = "setenv")]
    private static extern int SetEnv(string name, string value, int overwrite);

    /// <summary>
    /// With the device layer in, our pipelines are kept on disk by us (<c>PipelineDiskCache</c>), one folder per stack
    /// version with old versions deleted. The drivers' own disk caches (NVIDIA's, Mesa's for AMD and Intel) would keep a
    /// second copy of every version ever built, capped at 1 GB and evicting what is current, so they are off for this
    /// process. Set natively (the drivers read the C environment) before the device exists; a value the user set wins.
    /// </summary>
    private static void DriverCachesOff()
    {
        if (!OperatingSystem.IsLinux() || !DeviceLayer.CachesPipelines)
            return;
        SetEnv("__GL_SHADER_DISK_CACHE", "0", 0);
        SetEnv("MESA_SHADER_CACHE_DISABLE", "true", 0);
    }
}
