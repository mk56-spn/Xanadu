using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang.Spine;

/// <summary>
/// How playback raises the consumed structural-change events (Docs/xslang/spine.md §9.4g): <c>_spineRaise</c> from
/// <c>_spine_pb_move_at</c>, after a move has placed its row or before a delete clears its node, so the old state is still
/// there, and <c>_spineRaiseRelation</c> from a relation's playback. Each row goes to its stream keyed by the recording step's program index (<c>_spineStep</c>)
/// and the entity id, so the sort step orders a frame's changes deterministically by emitter then entity. The carry's
/// playback runs under <see cref="SpineChangeEvents.SuppressedStep"/> and raises nothing. The streams are a table
/// (<see cref="SpineTables"/>), so playback is one code whatever a game listens for.
/// </summary>
internal static class SpineChangePlayback
{
    public static void Tables(SpineSlots slots, SpineTables tables)
    {
        List<string> rows = [];
        foreach (SpineEventSlot evt in slots.Events)
        {
            if (evt.Change is not { } change)
                continue;
            string row = evt.RowType;
            string held = change switch
            {
                ChangeEventKind.Removed or ChangeEventKind.RelationRemoved => SpineTables.FieldAt(row, "old") + " / 4u",
                ChangeEventKind.RelationAdded => SpineTables.FieldAt(row, "value") + " / 4u",
                _ => "0u",
            };
            string key = change is ChangeEventKind.RelationAdded or ChangeEventKind.RelationRemoved ? SpineTables.FieldAt(row, "key") + " / 4u" : "0u";
            rows.AddRange([$"{(int)change}u", $"{evt.SubjectKind ?? 0u}u", $"{evt.BdaSlot}u", $"{evt.OrderBdaSlot}u",
                $"{evt.CountBdaSlot}u", $"{SpineAbi.SizeOf(row)} / 4u", held, key]);
        }

        tables.Add("ChangeStreams", rows, 4);
        tables.Number("_spineChangeStreamCount", rows.Count / 8);
    }

    public static string Source => $$"""
        struct SpineStream
        {
            uint change; uint subject; uint rows; uint order;
            uint counts; uint words; uint held; uint key;
        };
        SpineStream _spineStream(uint s) { return *(SpineStream*)(_spineChangeStreams() + s * 2u); }
        /// A new row of a stream, zeroed but for its entity, and its place in the order; the first row when there is no room.
        bool _spineStreamAdd(SpineStream s, uint id, uint order, out uint* row)
        {
            uint* counts; uint* rows; _SpineEventKey* keys;
            { {{SpineAbi.SlotAt("s.counts")}} counts = (uint*)_a; }
            { {{SpineAbi.SlotAt("s.rows")}} rows = (uint*)_a; }
            { {{SpineAbi.SlotAt("s.order")}} keys = (_SpineEventKey*)_a; }
            row = rows;
            uint i;
            InterlockedAdd(counts[0], 1u, i);
            if (i >= counts[1]) { _spineFail(SPINE_ERR_EVENTS, (s.counts << 16u) | min(i + 1u, 0xFFFFu)); return false; }
            row = rows + i * s.words;
            for (uint w = 0u; w < s.words; w++) row[w] = 0u;
            row[0] = id; row[1] = _spineNodes()[id].rev;
            _SpineEventKey k = { _spineStep, id, order, i };
            keys[i] = k;
            return true;
        }
        /// What the change of entity `id` raises: from archetype `old` (its row there) to `t`, or deleted when `t` is SPINE_NONE.
        void _spineRaise(uint id, bool alive, uint old, uint from, uint t)
        {
            if (_spineStep == {{Quiet}}) return;
            for (uint k = 0u; k < _spineChangeStreamCount; k++)
            {
                SpineStream s = _spineStream(k);
                bool shape = s.change == {{(int)ChangeEventKind.Added}}u || s.change == {{(int)ChangeEventKind.TagAdded}}u;
                bool gone = s.change == {{(int)ChangeEventKind.Removed}}u || s.change == {{(int)ChangeEventKind.TagRemoved}}u;
                bool raised = t == SPINE_NONE ? s.change == {{(int)ChangeEventKind.Despawned}}u : s.change == {{(int)ChangeEventKind.Spawned}}u && !alive;
                if (t != SPINE_NONE && (shape || gone))
                {
                    bool had = alive && _spineIn(old, s.subject), has = _spineArchHas(t, s.subject);
                    raised = shape ? !had && has : had && !has;
                }
                uint* row;
                if (!raised || !_spineStreamAdd(s, id, 0u, row) || s.change != {{(int)ChangeEventKind.Removed}}u) continue;
                uint stride = _spineStrides()[s.subject];
                uint* was = (uint*)(_spineColumn(old, s.subject) + uint64_t(from) * uint64_t(stride));
                for (uint w = 0u; s.held + w < s.words && w < stride / 4u; w++) row[s.held + w] = was[w];
            }
        }
        /// A relation's row that appeared or vanished, its value at `value`.
        void _spineRaiseRelation(uint stream, SpineRel r, uint owner, uint key, uint* value)
        {
            uint* row;
            SpineStream s = _spineStream(stream);
            if (_spineStep == {{Quiet}} || !_spineStreamAdd(s, owner, key, row)) return;
            row[s.key] = value[r.key];
            if (r.link != 0u) row[s.key + 1u] = value[r.key + 1u];
            for (uint w = 0u; w < r.value; w++) row[s.held + w] = value[w];
        }

        """;

    private static string Quiet => $"0x{SpineChangeEvents.SuppressedStep:X8}u";
}
