using System;
using System.Collections.Generic;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Plans made once however many ask: one asked for while it compiles is waited for, and the last few are given again. A
/// launch so starts its plans before anything asks for them.
/// </summary>
internal static class SpinePlansMade
{
    private const int Kept = 2;

    private static readonly List<(string Key, Lazy<SpinePlan> Plan)> Plans = [];

    /// <summary>The plan of <paramref name="key"/> (<see cref="SpinePlanCache.KeyPath"/>), made by <paramref name="make"/> when there is none yet; every time without a key.</summary>
    public static SpinePlan Get(string? key, Func<SpinePlan> make)
    {
        if (key is null)
            return make();
        Lazy<SpinePlan>? plan;
        lock (Plans)
        {
            plan = Plans.Find(p => p.Key == key).Plan;
            if (plan is null)
            {
                Plans.Add((key, plan = new Lazy<SpinePlan>(make)));
                if (Plans.FindAll(p => p.Plan.IsValueCreated) is { Count: > Kept } done)
                    Plans.Remove(done[0]);
            }
        }
        try
        {
            return plan.Value;
        }
        catch
        {
            lock (Plans)
                Plans.RemoveAll(p => p.Plan == plan);
            throw;
        }
    }
}
