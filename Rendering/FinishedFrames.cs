using System.Collections.Generic;
using MoonWorks.Graphics;

namespace Xanadu.Rendering;

/// <summary>
/// Which frames the GPU has finished: the host hands over each frame's submit fence, and the renderer asks before it
/// reads anything back. The GPU runs submissions in order, so a finished frame means every one before it is too.
/// </summary>
internal sealed class FinishedFrames(GraphicsDevice device)
{
    private readonly Queue<(long Frame, Fence Fence)> _pending = new();

    /// <summary>The newest frame known finished; 0 before any.</summary>
    public long Newest { get; private set; }

    public void Submitted(long frame, Fence fence) => _pending.Enqueue((frame, fence));

    /// <summary>Waits for the oldest frames until at most <paramref name="most"/> are unfinished.</summary>
    public void Wait(int most)
    {
        while (_pending.Count > most)
        {
            (long frame, Fence fence) = _pending.Dequeue();
            device.WaitForFence(fence);
            device.ReleaseFence(fence);
            Newest = frame;
        }
    }

    /// <summary>Lets go of every fence that has signalled, and moves <see cref="Newest"/> up to the last of them.</summary>
    public void Poll()
    {
        while (_pending.TryPeek(out (long Frame, Fence Fence) next) && device.QueryFence(next.Fence))
        {
            _pending.Dequeue();
            device.ReleaseFence(next.Fence);
            Newest = next.Frame;
        }
    }
}
