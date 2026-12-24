using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// <see cref="AutoLaps"/> for a Spine plan, for the bench (<c>Tools/Bench</c>): while laps are on, the plan gets the laps
/// outbox and the cycle clock, and every entry it runs (each Doll 1 step, its args, draw prep and the sort, each look's
/// corners and fragments) starts a lap first thing and ends it on every way out. Slots are handed out under
/// <see cref="Stack"/>.
/// </summary>
public static class SpineLaps
{
    /// <summary>The name a Spine plan's entries are timed under (<see cref="AutoLaps.Entries"/>).</summary>
    public const string Stack = "spine";

    internal const string Cycles = "xanadu.cycles";

    /// <summary><paramref name="ir"/> with the laps outbox and the clock's import while laps are on; else as it is.</summary>
    internal static SpineIr Prepare(SpineIr ir)
    {
        if (!AutoLaps.On || ir.Outboxes.Any(o => o.Name == AutoLaps.List))
            return ir;
        // A plan replaces the world's last one, and its laps outbox with it: slots start again.
        AutoLaps.Forget(Stack);
        List<SpineOutbox> outboxes = [.. ir.Outboxes, new SpineOutbox(AutoLaps.List, "uint", (AutoLaps.Slots * AutoLaps.Words).ToString(), false)];
        List<string> imports = [.. ir.SlangImports];
        if (!imports.Contains(Cycles))
            imports.Add(Cycles);
        return ir with { Outboxes = outboxes, SlangImports = imports };
    }

    /// <summary>The lap helpers, in the shared header; empty while laps are off.</summary>
    internal static string Header() => !AutoLaps.On ? "" : $$"""
        static uint _spineLapAt = 0u;
        void _spineLapBegin() { _spineLapAt = cycleCount(); }
        void _spineLapEnd(uint slot)
        {
            uint spent = WaveActiveSum(cycleCount() - _spineLapAt);
            uint threads = WaveActiveCountBits(true);
            if (!WaveIsFirstLane())
                return;
            uint* laps = _spineOutbox_{{AutoLaps.List}}();
            uint at = slot * {{AutoLaps.Words}}u, before;
            InterlockedAdd(laps[at], spent, before);
            if (before + spent < before)
                InterlockedAdd(laps[at + 1u], 1u, before);
            InterlockedAdd(laps[at + 2u], threads, before);
            if (before + threads < before)
                InterlockedAdd(laps[at + 3u], 1u, before);
        }

        """;

    /// <summary>The first line of a timed entry, named <paramref name="entry"/>; empty while laps are off.</summary>
    internal static string Begin(string entry) =>
        !AutoLaps.On ? "" : $"    _spineLapBegin(); defer _spineLapEnd({AutoLaps.SlotOf(Stack, PackageManifests.Readable(entry))}u);";
}
