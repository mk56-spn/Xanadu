using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The relation types as the engine's passes know them (playback, the IDE's edits and its pick): a row of numbers a type
/// (<see cref="SpineTables"/>), so those passes hold one code for whatever relations a game declares. A type's rows are
/// words: its value, then its owner's id (<see cref="SpineRelations.Types"/>).
/// </summary>
internal static class SpineRelationTypes
{
    public static void Tables(SpineSlots slots, SpineTables tables)
    {
        string Stream(SpineRelationSlot rel, ChangeEventKind change) =>
            slots.Events.Where(e => e.Change is not null).Index().Where(e => e.Item.Change == change && e.Item.Subject == rel.Name).Select(e => $"{e.Index}u").FirstOrDefault("0xFFFFFFFFu");
        tables.Number("_spineRelationCount", slots.Relations.Count);
        tables.Add("RelationTypes", slots.Relations.SelectMany(rel =>
        {
            string n = rel.Name;
            int index = slots.Indexes.FirstOrDefault(i => i.ComponentKind < 0 && i.Name == n)?.MetaBdaSlot ?? 0;
            return new[]
            {
                $"{rel.RowsBdaSlot}u", $"{rel.SpareBdaSlot}u", $"{rel.WorkBdaSlot}u", $"{SpineAbi.SizeOf(SpineRelations.Row(n))} / 4u",
                $"{SpineAbi.SizeOf(n)} / 4u", SpineTables.FieldAt(n, rel.Key) + " / 4u", SpineTables.FieldAt(SpineRelations.Row(n), "owner") + " / 4u", rel.Link ? "1u" : "0u",
                $"{index}u", Stream(rel, ChangeEventKind.RelationAdded), Stream(rel, ChangeEventKind.RelationRemoved), "0u",
            };
        }), 4);
    }

    public static string Source => $$"""
        struct SpineRel
        {
            uint rows; uint spare; uint work; uint words;
            uint value; uint key; uint owner; uint link;
            uint index; uint added; uint removed; uint pad;
            /// How many rows it has: the head of its rows' buffer.
            uint* head() { {{SpineAbi.SlotAt("rows")}} return (uint*)_a; }
            uint* row(uint i) { {{SpineAbi.SlotAt("rows")}} return (uint*)(_a + {{SpineRelationSlot.HeadBytes}}ull) + i * words; }
            uint* spareRow(uint i) { {{SpineAbi.SlotAt("spare")}} return (uint*)_a + i * words; }
            uint* works() { {{SpineAbi.SlotAt("work")}} return (uint*)_a; }
            uint* gather() { return works() + {{SpineRelations.WorkWords}}u + 8u * works()[{{SpineRelations.CapacityWord}}]; }
            uint ownerOf(uint i) { return row(i)[owner]; }
            uint keyOf(uint i) { return row(i)[key]; }
            /// The first row of `id`'s or after it.
            uint lower(uint id)
            {
                uint lo = 0u, hi = head()[0];
                while (lo < hi) { uint mid = (lo + hi) >> 1u; if (ownerOf(mid) < id) lo = mid + 1u; else hi = mid; }
                return lo;
            }
            /// `id`'s rows: the first, and how many.
            uint2 of(uint id) { uint first = lower(id); return uint2(first, lower(id + 1u) - first); }
        };
        SpineRel _spineRel(uint type) { return *(SpineRel*)(_spineRelationTypes() + type * 3u); }

        """;
}
