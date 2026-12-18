using System;
using System.Collections.Generic;
using MoonWorks.Graphics;

namespace Xanadu.Spine;

/// <summary>
/// Holds GPU resources that SDL_GPU cannot reference-count (BDA buffers, bindless textures, and DGC execution-set
/// pipelines) until the GPU fence for every frame that may still read them has signalled, then disposes them.
/// </summary>
internal sealed class SpineRetire(GraphicsDevice device, Func<(long Current, long Finished)>? gpuFrames = null) : IDisposable
{
    /// <summary>Fallback delay when no host fence tracker is supplied (e.g. headless tests).</summary>
    private const int FallbackDelay = SpineReadbackRing.RingDepth * 2;

    /// <summary>Cap when many reloads land while paused (RunFrame isn't ticking): wait for GPU idle and drain.</summary>
    private const int PauseCap = 64;

    private readonly List<(long SafeAfter, IDisposable Resource)> _pending = [];
    private long _steps;

    /// <summary>Queues <paramref name="resource"/> to be disposed once the current and prior GPU frames have finished.</summary>
    public void Defer(IDisposable? resource)
    {
        if (resource is null)
            return;
        if (_pending.Count >= PauseCap)
        {
            device.Wait();
            DrainAll();
        }
        // Current + 1 covers both between-frame reloads (before Render increments FrameNumber) and in-frame carries.
        long safeAfter = gpuFrames is not null ? gpuFrames().Current + 1 : _steps + FallbackDelay;
        _pending.Add((safeAfter, resource));
    }

    /// <summary>Ticks at frame start (before this frame's work is recorded), freeing resources whose GPU fence has signalled.</summary>
    public void Step()
    {
        _steps++;
        if (_pending.Count == 0)
            return;
        long done = gpuFrames is not null ? gpuFrames().Finished : _steps;
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            (long safeAfter, IDisposable resource) = _pending[i];
            if (done >= safeAfter)
            {
                _pending.RemoveAt(i);
                resource.Dispose();
            }
        }
    }

    /// <summary>Waits for the GPU to finish all in-flight command buffers and disposes every pending resource.</summary>
    public void Dispose()
    {
        if (_pending.Count == 0)
            return;
        device.Wait();
        DrainAll();
    }

    private void DrainAll()
    {
        while (_pending.Count > 0)
        {
            IDisposable resource = _pending[^1].Resource;
            _pending.RemoveAt(_pending.Count - 1);
            resource.Dispose();
        }
    }
}
