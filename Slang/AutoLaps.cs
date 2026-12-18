using System.Collections.Generic;

namespace Xanadu.Slang;

/// <summary>
/// Every entry of every stack timed by the GPU's own clock (<c>xanadu.cycles</c>), for the shader bench
/// (<c>Tools/Bench</c>). While <see cref="On"/>, the lowering adds an outbox (<see cref="List"/>) and two helpers, and
/// each wrapper starts a lap just before it calls the stack's function and ends it on every way out (<c>defer</c>), so
/// no stack is edited and none carries the laps when it is off. A slot is one entry: its cycles, summed over its threads
/// (each wave adds its sum once), and how many threads ran it, each as a 64-bit count in two words. The counts only grow;
/// what they gained between two read backs is what the frames between cost.
/// </summary>
public static class AutoLaps
{
    /// <summary>The outbox the laps are kept in, which the bench reads back.</summary>
    public const string List = "xanaduLaps";

    /// <summary>How many entries a stack can time, and the words each takes (cycles low, high; threads low, high).</summary>
    public const int Slots = 256, Words = 4;

    private const string Began = "xanaduLapBegin", Ended = "xanaduLapEnd";

    private static readonly object Lock = new();
    private static readonly Dictionary<string, List<string>> Named = [];

    /// <summary>Whether compiles time their entries. Set once, before anything compiles: the bench's switch.</summary>
    public static bool On { get; set; }

    /// <summary><paramref name="source"/> with the outbox and helpers added while <see cref="On"/>; else as it is.</summary>
    public static string Lower(string source) => !On ? source : source + $$"""

        #line 1 "laps (generated).xs"
        outbox uint {{List}}[{{Slots * Words}}];

        #line 1 "laps (generated)"
        import xanadu.cycles;
        static uint xanaduLapAt = 0u;
        void {{Began}}() { xanaduLapAt = cycleCount(); }
        void {{Ended}}(uint slot)
        {
            uint spent = WaveActiveSum(cycleCount() - xanaduLapAt);
            uint threads = WaveActiveCountBits(true);
            if (!WaveIsFirstLane())
                return;
            uint at = slot * {{Words}}u, before;
            InterlockedAdd({{List}}[at], spent, before);
            if (before + spent < before)
                InterlockedAdd({{List}}[at + 1u], 1u, before);
            InterlockedAdd({{List}}[at + 2u], threads, before);
            if (before + threads < before)
                InterlockedAdd({{List}}[at + 3u], 1u, before);
        }

        """;

    /// <summary>
    /// The line a wrapper puts just before it calls <paramref name="entry"/> of stack <paramref name="stack"/>: the lap
    /// starts, and ends whichever way the entry leaves. Empty when the body (<paramref name="source"/>) has no laps.
    /// </summary>
    public static string Begin(string stack, string entry, string source) =>
        !On || !source.Contains(Began, StringComparison.Ordinal) ? ""
            : $"effect0::{Began}(); defer effect0::{Ended}({SlotOf(stack, entry)}u);";

    /// <summary>The entries <paramref name="stack"/> has timed, by slot.</summary>
    public static IReadOnlyList<string> Entries(string stack)
    {
        lock (Lock)
            return Named.TryGetValue(stack, out List<string>? names) ? [.. names] : [];
    }

    /// <summary>Every stack that has timed an entry, by the name its compile gave it.</summary>
    public static IReadOnlyList<string> Stacks
    {
        get
        {
            lock (Lock)
                return [.. Named.Keys];
        }
    }

    /// <summary>Drops the slots <paramref name="stack"/> handed out, for a compile that replaces all of it.</summary>
    public static void Forget(string stack)
    {
        lock (Lock)
            Named.Remove(stack);
    }

    /// <summary>The slot <paramref name="entry"/> of <paramref name="stack"/> adds its laps to, handed out on first use.</summary>
    public static int SlotOf(string stack, string entry)
    {
        lock (Lock)
        {
            if (!Named.TryGetValue(stack, out List<string>? names))
                Named[stack] = names = [];
            int slot = names.IndexOf(entry);
            if (slot >= 0)
                return slot;
            if (names.Count == Slots)
                return Slots - 1;
            names.Add(entry);
            return names.Count - 1;
        }
    }

    /// <summary>Each slot's cycles and threads so far, from the list's reported bytes.</summary>
    public static (ulong Cycles, ulong Threads)[] Read(ReadOnlySpan<byte> list)
    {
        ReadOnlySpan<uint> words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(list);
        var slots = new (ulong, ulong)[Math.Min(Slots, words.Length / Words)];
        for (int k = 0; k < slots.Length; k++)
        {
            int at = k * Words;
            slots[k] = (words[at] | (ulong)words[at + 1] << 32, words[at + 2] | (ulong)words[at + 3] << 32);
        }

        return slots;
    }
}
