using MoonWorks.Graphics;
using Xanadu.Rendering;
using MwColor = MoonWorks.Graphics.Color;

namespace Xanadu.Host;

/// <summary>
/// Frames drawn at once after the presented one, never shown: what a shader IDE's RUN N asks for, so a stack runs as
/// fast as the GPU goes. Each is a whole frame of the renderer into the frame target, which the next presented frame
/// draws over. The host keeps drawing while the exe asks, for at most <see cref="Budget"/> of wall time, with at most
/// two frames in flight so the queue never runs far ahead of the GPU.
/// </summary>
internal static class HostBurst
{
    /// <summary>Wall time a host frame may spend on burst frames, so the window stays responsive.</summary>
    private static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(12);

    private const int MostInFlight = 2;

    /// <summary>
    /// Draws frames while <paramref name="next"/> asks for one (it steps whatever runs in them) and time is left, each with
    /// its <paramref name="offscreen"/> passes (a GPU world's frame is one) before the renderer's.
    /// </summary>
    public static void Run(GraphicsDevice device, CanvasRenderer renderer, Texture target, float seconds, Func<bool> next, Action<CommandBuffer> offscreen)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        Core.Maths.Color background = Xanadu.Ui.Ecs.Ui.UiThemes.Default.Backdrop;
        var clear = new MwColor(background.R, background.G, background.B, 1f);
        while (System.Diagnostics.Stopwatch.GetElapsedTime(started) < Budget && next())
        {
            renderer.HoldFramesInFlight(MostInFlight);
            CommandBuffer commands = device.AcquireCommandBuffer();
            using (commands.Scope("burst frame"))
            {
                offscreen(commands);
                renderer.Render(commands, target, clear, seconds);
            }
            renderer.Submitted(device.SubmitAndAcquireFence(commands));
        }
    }
}
