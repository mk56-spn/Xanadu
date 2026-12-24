using System.Collections.Generic;

namespace Xanadu.Slang.Spine;

/// <summary>
/// What makes a playback come out the same whichever of its threads ran first (<see cref="SpinePlaybackCodegen"/>): the entities that
/// arrive in an archetype take its new rows in the order of their ids, freed ids go on the stack in that order, and the rows
/// that leave are listed in row order, for the holes they make to be filled in that order.
/// </summary>
internal static class SpinePlaybackOrder
{
    /// <summary>The most entries sorted by each counting those before it; more take a bitonic sort's rounds.</summary>
    private const int Few = 128;

    public static IEnumerable<(string Entry, string Body)> Bodies()
    {
        yield return ("_spine_pb_order", $$"""
            bool _spinePbLess(uint2 a, uint2 b) { return a.x < b.x || (a.x == b.x && a.y < b.y); }
            /// How many entries of a list in order come before `e`.
            uint _spinePbBefore(uint2* list, uint n, uint2 e)
            {
                uint lo = 0u, hi = n;
                while (lo < hi) { uint mid = (lo + hi) / 2u; if (_spinePbLess(list[mid], e)) lo = mid + 1u; else hi = mid; }
                return lo;
            }
            /// Puts a list in order, every thread at once; its room is a power of two, at least n.
            void _spinePbSort(uint t, uint2* list, uint n)
            {
                if (n < 2u) return;
                if (n <= {{Few}}u)
                {
                    uint2 own = t < n ? list[t] : uint2(0u, 0u);
                    uint place = 0u;
                    for (uint i = 0u; t < n && i < n; i++) if (_spinePbLess(list[i], own) || (i < t && all(list[i] == own))) place++;
                    DeviceMemoryBarrierWithGroupSync();
                    if (t < n) list[place] = own;
                    DeviceMemoryBarrierWithGroupSync();
                    return;
                }
                uint size = 1u << (firstbithigh(n - 1u) + 1u);
                for (uint i = n + t; i < size; i += {{SpinePlan.PlaybackThreads}}u) list[i] = uint2(SPINE_NONE, SPINE_NONE);
                DeviceMemoryBarrierWithGroupSync();
                for (uint k = 2u; k <= size; k <<= 1u)
                    for (uint j = k >> 1u; j > 0u; j >>= 1u)
                    {
                        // Each thread its own pairs: the i-th place whose bit j is 0.
                        for (uint p = t; p < size / 2u; p += {{SpinePlan.PlaybackThreads}}u)
                        {
                            uint i = ((p & ~(j - 1u)) << 1u) | (p & (j - 1u)), l = i | j;
                            uint2 a = list[i], b = list[l];
                            if (_spinePbLess(b, a) == ((i & k) == 0u)) { list[i] = b; list[l] = a; }
                        }
                        DeviceMemoryBarrierWithGroupSync();
                    }
            }
            void _spine_pb_order_at(uint t)
            {
                uint n = _spinePbChanges();
                for (uint i = t; i < n; i += {{SpinePlan.PlaybackThreads}}u)
                {
                    uint* r = _spineChange(i);
                    uint flags = r[SPINE_C_FLAGS], id = r[SPINE_C_ID], to = SPINE_NONE;
                    if ((flags & SPINE_F_DELETE) != 0u) { if ((flags & SPINE_F_ALIVE) != 0u && id >= SPINE_CPU_ENTITIES) to = SPINE_NONE - 1u; }
                    else if ((flags & SPINE_F_MOVES) != 0u) to = r[SPINE_C_TARGET];
                    _spineArrivals()[i] = uint2(to, id);
                    bool leaves = (flags & SPINE_F_ALIVE) != 0u && (flags & SPINE_F_MOVES) != 0u;
                    _spineLeavers()[i] = leaves ? uint2(r[SPINE_C_OLD], r[SPINE_C_ROW]) : uint2(SPINE_NONE, SPINE_NONE);
                }
                DeviceMemoryBarrierWithGroupSync();
                _spinePbSort(t, _spineArrivals(), n);
                if (_spineWorld()->holeTotal > 0u) _spinePbSort(t, _spineLeavers(), n);
                for (uint i = t; i < n; i += {{SpinePlan.PlaybackThreads}}u)
                {
                    uint2 e = _spineArrivals()[i];
                    if (e.x != SPINE_NONE) _spineChange(_spineChangeOf()[e.y])[SPINE_C_SLOT] = i - _spinePbBefore(_spineArrivals(), n, uint2(e.x, 0u));
                }
            }
            """);

        // The ids this step's spawns took leave the free stack, and the ids never given out before move past them. Those in
        // between that no thread took stay, in the order they stood, those new to the stack on top, the lowest last. When
        // every one was taken, as when each thread makes the same, there is nothing to look through.
        yield return ("_spine_pb_ids", $$"""
            groupshared uint _spinePbKept[32];
            void _spine_pb_ids_at(uint t)
            {
                SpineWorldMeta* w = _spineWorld();
                uint end = w->spawnEnd, taken = w->spawned, free = w->freeTop, next = w->sequenceId, stacked = min(end, free), at = free - stacked;
                DeviceMemoryBarrierWithGroupSync();
                for (uint from = 0u; end != taken && from < end; from += {{SpinePlan.PlaybackThreads}}u)
                {
                    uint i = from + t, id = SPINE_NONE, was;
                    if (i < end) id = i < stacked ? _spineFreeIds()[free - stacked + i] : next + (end - 1u - i);
                    if (id != SPINE_NONE)
                    {
                        uint c = _spineChangeOf()[id];
                        if (c < SPINE_CHANGES && (_spineChange(c)[SPINE_C_FLAGS] & (SPINE_F_CREATE | SPINE_F_DELETE)) == SPINE_F_CREATE) id = SPINE_NONE;
                    }
                    if (t < 32u) _spinePbKept[t] = 0u;
                    AllMemoryBarrierWithGroupSync();
                    if (id != SPINE_NONE) InterlockedOr(_spinePbKept[t >> 5u], 1u << (t & 31u), was);
                    AllMemoryBarrierWithGroupSync();
                    uint before = 0u, kept = 0u;
                    for (uint b = 0u; b < 32u; b++)
                    {
                        if (b < (t >> 5u)) before += countbits(_spinePbKept[b]);
                        kept += countbits(_spinePbKept[b]);
                    }
                    before += countbits(_spinePbKept[t >> 5u] & ((1u << (t & 31u)) - 1u));
                    if (id != SPINE_NONE) _spineFreeIds()[at + before] = id;
                    at += kept;
                    AllMemoryBarrierWithGroupSync();
                }
                if (t == 0u) { w->freeBase = at; w->sequenceId = next + (end - stacked); }
            }
            """);
    }
}
