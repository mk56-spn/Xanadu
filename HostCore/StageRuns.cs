using System.Collections.Generic;
using Xanadu.Core.Diagnostics;

namespace Xanadu.Host;

/// <summary>
/// The frames a stage has recorded since it was made, and which of them the GPU has finished: what its world's readbacks
/// are numbered by.
/// </summary>
internal sealed class StageRuns(string name)
{
    /// <summary>Each frame recorded and not yet known finished, with the renderer's frame it was submitted in.</summary>
    private readonly Queue<(long Run, long In)> _unfinished = new();

    /// <summary>Holds the launch open while the first frame isn't finished: its picture is what the launch is for.</summary>
    private LaunchTrace.Scope _first;

    /// <summary>The number the next frame gets, never going back.</summary>
    public long Next { get; private set; }

    /// <summary>The newest frame the GPU has finished; -1 before any.</summary>
    public long Finished { get; private set; } = -1;

    /// <summary>A frame was recorded, submitted with the renderer's frame <paramref name="rendererFrame"/>.</summary>
    public void Recorded(long rendererFrame)
    {
        if (Next == 0)
            _first = LaunchTrace.Span($"{name}: first frame on the GPU");
        _unfinished.Enqueue((Next++, rendererFrame));
    }

    /// <summary>The renderer's frames up to <paramref name="newest"/> are finished.</summary>
    public void Take(long newest)
    {
        bool seen = Finished >= 0;
        while (_unfinished.TryPeek(out (long Run, long In) next) && next.In <= newest)
            Finished = _unfinished.Dequeue().Run;
        if (!seen && Finished >= 0)
        {
            LaunchTrace.Mark($"{name}: first picture");
            _first.Dispose();
        }
    }
}
