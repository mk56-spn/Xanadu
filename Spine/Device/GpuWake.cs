using System.Threading.Tasks;
using Xanadu.Core;

namespace Xanadu.Spine.Device;

/// <summary>
/// Brings the GPU's clock back up when frames run late at a low one. NVIDIA's driver lowers it while little is asked of
/// the card (a launch that compiles for some seconds is enough) and doesn't raise it for a load as light as ours: the
/// same frame then takes 15 ms, not 1.5, for as long as the program runs. What does raise it is a device closing, so a
/// process beside ours opens one and closes it (<see cref="DeviceLayer.Wake"/>); at full clock our load holds it there.
/// </summary>
internal static class GpuWake
{
    /// <summary>Frames in a row over the budget on the GPU alone before the clock is looked at, and how long until it may be again.</summary>
    private const int Late = 20, AgainMs = 5000;

    /// <summary>The performance states from this one down are low clocks (P0 is the highest).</summary>
    private const int Low = 4;

    private static int _late;
    private static long _next;

    /// <summary>A frame's time on the GPU.</summary>
    public static void Frame(double ms)
    {
        _late = ms > FrameTarget.BudgetMs ? _late + 1 : 0;
        if (_late < Late || Environment.TickCount64 < _next)
            return;
        _late = 0;
        _next = Environment.TickCount64 + AgainMs;
        Task.Run(() =>
        {
            if (GpuClocks.State() >= Low)
                DeviceLayer.Wake();
        });
    }
}
