using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// What an archetype's key is asked for. A component or a tag has a bit there, at its kind. A prefab has none: the key's
/// last word holds the number of the one the archetype's entities were made from, and as a prefab and everything built on it
/// are numbers in a row (<see cref="SpinePrefab"/>), a prefab is asked for by its <em>mark</em>, the first number and how many
/// follow it. A mark stands wherever a kind does (<c>_spineKeyHas</c>), told apart by its top bit.
/// </summary>
internal static class SpineKinds
{
    /// <summary>The kind a command that sets or clears an entity's prefab is recorded under: no component or tag has it.</summary>
    public const int PrefabCommand = 255;

    /// <summary>The most kinds a world has: a command keeps its kind in 8 bits, and one is <see cref="PrefabCommand"/>'s.</summary>
    public const int Most = PrefabCommand;

    /// <summary>The most prefabs a program has: a mark keeps how many follow in 15 bits.</summary>
    public const int MostPrefabs = 0x7FFF;

    /// <summary>The mark every key has, one of no prefab too, and the mark none has.</summary>
    public const uint Every = 0xFFFF0000, Never = 0x8000FFFF;

    private const uint Prefab = 0x80000000;

    /// <summary>The mark of the <paramref name="span"/> numbers from <paramref name="number"/> on.</summary>
    public static uint Mark(int number, int span) => Prefab | (uint)(span - 1) << 16 | (uint)number;

    public static bool IsMark(uint kind) => (kind & Prefab) != 0;

    /// <summary>What to ask a key for <paramref name="name"/> by: a component's or tag's kind, or a prefab's mark; null when the plan has none of that name.</summary>
    public static uint? Of(IReadOnlyList<SpineComponentSlot> components, IReadOnlyList<SpineTagBit> tags, IReadOnlyList<SpinePrefabSlot> prefabs, string name) =>
        components.FirstOrDefault(c => c.Name == name) is { } component ? (uint)component.Kind
        : tags.FirstOrDefault(t => t.Name == name) is { } tag ? (uint)tag.Kind
        : prefabs.FirstOrDefault(p => p.Name == name)?.Mark;

    public static uint? Of(SpineSlots slots, string name) => Of(slots.Components, slots.Tags, slots.Prefabs, name);

    /// <summary>The marks among <paramref name="kinds"/> as one that asks for all of them: two either nest or share nothing.</summary>
    public static uint Within(IEnumerable<uint> kinds)
    {
        uint within = Every;
        foreach (uint mark in kinds.Where(IsMark))
            within = Holds(within, mark) ? mark : Holds(mark, within) ? within : Never;
        return within;
    }

    /// <summary>The marks among <paramref name="kinds"/> no other of them holds, runs that meet as one.</summary>
    public static List<uint> Apart(IEnumerable<uint> kinds)
    {
        List<uint> apart = [];
        foreach (uint mark in kinds.Where(IsMark).Distinct().OrderBy(First).ThenByDescending(End))
        {
            if (apart.Count > 0 && Holds(apart[^1], mark))
                continue;
            if (apart.Count > 0 && End(apart[^1]) == First(mark))
                apart[^1] = Mark(First(apart[^1]), End(mark) - First(apart[^1]));
            else
                apart.Add(mark);
        }

        return apart;
    }

    private static int First(uint mark) => (int)(mark & 0xFFFF);

    private static int End(uint mark) => First(mark) + (int)((mark >> 16) & 0x7FFF) + 1;

    private static bool Holds(uint mark, uint other) => First(mark) <= First(other) && End(mark) >= End(other);
}
