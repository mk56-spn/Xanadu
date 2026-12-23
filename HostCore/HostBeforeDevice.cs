using Xanadu.Rendering;

namespace Xanadu.Host;

/// <summary>What has to be in place before SDL makes the graphics device: our Vulkan layers and the late-tick log.</summary>
internal static class HostBeforeDevice
{
    private static bool _installed;

    /// <summary>Again does nothing: a launch that has the driver's workers start first thing calls it before its first host is made.</summary>
    public static void Install()
    {
        if (_installed)
            return;
        _installed = true;
        GpuTimes.Install();
        DeviceLayer.Install();
        DriverCachesOff();
        HostLateTickLog.Install();
    }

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
        NativeEnvironment.Default("__GL_SHADER_DISK_CACHE", "0");
        NativeEnvironment.Default("MESA_SHADER_CACHE_DISABLE", "true");
    }
}
