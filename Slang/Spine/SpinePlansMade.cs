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

    private static readonly List<(string Key, CompileOnce<SpinePlan> Plan)> Plans = [];

    /// <summary>The plan of <paramref name="key"/> (<see cref="SpinePlanCache.KeyPath"/>), made by <paramref name="make"/> when there is none yet; every time without a key.</summary>
    public static SpinePlan Get(string? key, Func<SpinePlan> make) =>
        key is null ? make() : CompileOnce<SpinePlan>.Get(() => Find(key, make), Drop);

    private static CompileOnce<SpinePlan> Find(string key, Func<SpinePlan> make)
    {
        lock (Plans)
        {
            Plans.RemoveAll(p => p.Plan.Dead);
            if (Plans.Find(p => p.Key == key).Plan is { } found)
                return found;
            var plan = new CompileOnce<SpinePlan>(make);
            Plans.Add((key, plan));
            if (Plans.FindAll(p => p.Plan.Made) is { Count: > Kept } done)
                Plans.Remove(done[0]);
            return plan;
        }
    }

    private static void Drop(CompileOnce<SpinePlan> plan)
    {
        lock (Plans)
            Plans.RemoveAll(p => p.Plan == plan);
    }
}
