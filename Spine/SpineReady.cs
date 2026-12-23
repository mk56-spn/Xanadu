using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// Pipelines made ahead of the world that will run them (<see cref="SpinePipelineCache.Warm"/>), each plan's for the
/// first world of it to take: the frame that shows a world makes none. Any thread.
/// </summary>
internal static class SpineReady
{
    /// <summary>How many plans' wait at most: an edit can be compiled and never shown, as the next one came first.</summary>
    private const int Most = 3;

    private static readonly List<(SpinePlan Plan, SpinePipelines Made)> Waiting = [];

    public static void Keep(SpinePlan plan, SpinePipelines made)
    {
        SpinePipelines? unwanted = null;
        lock (Waiting)
        {
            Waiting.Add((plan, made));
            if (Waiting.Count > Most)
            {
                unwanted = Waiting[0].Made;
                Waiting.RemoveAt(0);
            }
        }
        unwanted?.Dispose();
    }

    /// <summary>The pipelines waiting for a world of <paramref name="plan"/>, now that world's own; made here when none are.</summary>
    public static SpinePipelines Take(GraphicsDevice device, SpinePlan plan)
    {
        lock (Waiting)
        {
            int at = Waiting.FindIndex(waiting => ReferenceEquals(waiting.Plan, plan));
            if (at >= 0)
            {
                SpinePipelines made = Waiting[at].Made;
                Waiting.RemoveAt(at);
                return made;
            }
        }
        return new SpinePipelines(device, plan);
    }
}
