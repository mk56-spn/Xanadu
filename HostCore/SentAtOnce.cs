using MoonWorks.Graphics;
using Xanadu.Spine.Device;

namespace Xanadu.Host;

/// <summary>
/// A command buffer of its own inside the frame's, submitted when it is disposed: what a Spine world's frame is recorded
/// in. Its shaders reach the world by address, and SDL, which submits by itself when anything later in the frame makes a
/// texture, moves buffers as it does: commands still waiting would write to where the world was. It is timed in the
/// groups open around it.
/// </summary>
internal readonly ref struct SentAtOnce
{
    private readonly GpuPart _part;

    public CommandBuffer Commands { get; }

    public SentAtOnce(GraphicsDevice device)
    {
        Commands = device.AcquireCommandBuffer() ?? throw DeviceLoss.FromSdlError("SDL_AcquireGPUCommandBuffer");
        _part = GpuTimes.Part(Commands);
    }

    public void Dispose()
    {
        _part.Dispose();
        Commands.Device.Submit(Commands);
    }
}
