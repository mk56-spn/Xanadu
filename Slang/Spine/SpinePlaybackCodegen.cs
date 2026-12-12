using System.Collections.Generic;

namespace Xanadu.Slang.Spine;

/// <summary>How one playback pass is dispatched: one thread, an indirect count from the args table, or a group a touched archetype.</summary>
public enum SpinePlaybackSize { One, Commands, Changes, Touched, Tails }

/// <summary>One generated playback pass: its entry, threads a group and how many groups it runs.</summary>
public sealed record SpinePlaybackEntry(string Entry, int Threads, SpinePlaybackSize Size);

/// <summary>
/// Friflo's <c>CommandBuffer.Playback</c> on the GPU, run after every step
/// that records structural changes. In order: entity commands are claimed into one change record per entity; each
/// (entity, kind)'s last command wins (by its recorded order); each changed entity's target archetype is found in
/// the key hash or created; rows are reserved and full archetypes grow (power-of-two blocks from the pool); entities
/// move (deletes free their ids); holes left behind are filled from each archetype's tail; rows that arrived are
/// compacted down; counts settle; the winning adds' values are written. Every pass is generated against the plan's
/// kinds and strides; the indirect counts come from the one-thread passes (<see cref="SpinePlaybackSize"/>).
/// </summary>
internal static class SpinePlaybackCodegen
{
    /// <summary>Indirect args the playback uses, after the steps' and prep's (SpinePlan.PlaybackArgs).</summary>
    public const int ArgsCommands = 0, ArgsChanges = 1, ArgsTouched = 2, ArgsTails = 3, ArgsCount = 4;

    public static readonly IReadOnlyList<SpinePlaybackEntry> Entries =
    [
        new("_spine_pb_begin", 1, SpinePlaybackSize.One),
        new("_spine_pb_claim", 64, SpinePlaybackSize.Commands),
        new("_spine_pb_changes", 1, SpinePlaybackSize.One),
        new("_spine_pb_fold", 64, SpinePlaybackSize.Commands),
        new("_spine_pb_resolve", 64, SpinePlaybackSize.Changes),
        new("_spine_pb_create", 1, SpinePlaybackSize.One),
        new("_spine_pb_count", 64, SpinePlaybackSize.Changes),
        new("_spine_pb_plan", 1, SpinePlaybackSize.One),
        new("_spine_pb_grow", 1, SpinePlaybackSize.Touched),
        new("_spine_pb_copy", 64, SpinePlaybackSize.Touched),
        new("_spine_pb_move", 64, SpinePlaybackSize.Changes),
        new("_spine_pb_holes", 64, SpinePlaybackSize.Changes),
        new("_spine_pb_fill", 64, SpinePlaybackSize.Tails),
        new("_spine_pb_compact", 64, SpinePlaybackSize.Changes),
        new("_spine_pb_settle", 1, SpinePlaybackSize.Touched),
        new("_spine_pb_values", 64, SpinePlaybackSize.Commands),
        new("_spine_pb_clear", 64, SpinePlaybackSize.Commands),
        new("_spine_pb_end", 1, SpinePlaybackSize.One),
    ];

    /// <summary>Every playback entry's source, by <see cref="Entries"/>' names; the first carries the shared helpers.</summary>
    public static IEnumerable<(string Entry, string Source)> Sources(int argsBase)
    {
        // Every compute entry's source lands in one module: the helpers go in once, with the first.
        string shared = Helpers(argsBase);
        foreach ((string entry, string body) in SpinePlaybackPasses.Bodies())
        {
            yield return (entry, shared + body);
            shared = "";
        }
    }

    private static string Helpers(int argsBase) => $$"""
        static const uint _spinePbArgs = {{argsBase}}u;
        void _spinePbSetArgs(uint which, uint threads, uint group)
        {
            uint groups = (threads + group - 1u) / group;
            _spineArgs()[_spinePbArgs + which] = uint4(min(groups, 65535u), groups == 0u ? 0u : 1u, 1u, 0u);
        }
        uint _spinePbCommands() { return min(_spineWorld()->cmdCount, SPINE_CMDS); }
        uint _spinePbChanges() { return min(_spineWorld()->changeCount, SPINE_CHANGES); }
        uint _spinePbTouched() { return min(_spineWorld()->touchedTargets, SPINE_ARCHS); }

        uint _spineKeyHash(uint* key)
        {
            uint h = 2166136261u;
            for (uint w = 0u; w < SPINE_KEY_WORDS; w++) h = (h ^ key[w]) * 16777619u;
            return h;
        }
        bool _spineKeyIs(uint* a, uint* b)
        {
            for (uint w = 0u; w < SPINE_KEY_WORDS; w++) if (a[w] != b[w]) return false;
            return true;
        }
        /// The archetype with exactly this key, or SPINE_NONE (the hash holds archetype + 1; 0 is empty).
        uint _spineFindArch(uint* key)
        {
            uint* hash = _spineArchHash();
            uint slot = _spineKeyHash(key) & (SPINE_HASH - 1u);
            for (uint probe = 0u; probe < SPINE_HASH; probe++)
            {
                uint v = hash[slot];
                if (v == 0u) return SPINE_NONE;
                if (_spineKeyIs(_spineArch(v - 1u) + SPINE_A_KEY, key)) return v - 1u;
                slot = (slot + 1u) & (SPINE_HASH - 1u);
            }
            return SPINE_NONE;
        }
        /// A new archetype for `key` (one thread at a time): its columns' offsets a row of capacity, in kind order.
        uint _spineMakeArch(uint* key)
        {
            uint a = _spineWorld()->archCount;
            if (a >= SPINE_ARCHS) { _spineFail(SPINE_ERR_ARCHETYPES, a + 1u); return SPINE_NONE; }
            _spineWorld()->archCount = a + 1u;
            uint* r = _spineArch(a);
            for (uint i = 0u; i < SPINE_A_KEY; i++) r[i] = 0u;
            r[SPINE_A_BLOCK] = SPINE_NONE;
            uint at = 4u;
            for (uint w = 0u; w < SPINE_KEY_WORDS; w++) r[SPINE_A_KEY + w] = key[w];
            for (uint c = 0u; c < SPINE_COMPONENTS; c++)
            {
                bool has = ((key[c >> 5u] >> (c & 31u)) & 1u) != 0u;
                r[SPINE_A_COL + c] = has ? at : SPINE_NONE;
                if (has) at += _spineStrides[c];
            }
            r[SPINE_A_ROWBYTES] = at;
            uint* hash = _spineArchHash();
            uint slot = _spineKeyHash(key) & (SPINE_HASH - 1u);
            while (hash[slot] != 0u) slot = (slot + 1u) & (SPINE_HASH - 1u);
            hash[slot] = a + 1u;
            return a;
        }

        /// The fold slot of (entity, kind), claimed when `claim`; SPINE_NONE when absent or the fold is full.
        uint _spineFoldSlot(uint id, uint kind, bool claim)
        {
            uint key = ((id << 8u) | (kind & 255u)) + 1u;
            SpineFoldEntry* fold = _spineFold();
            uint slot = (key * 2654435761u) & (SPINE_FOLD - 1u);
            for (uint probe = 0u; probe < SPINE_FOLD; probe++)
            {
                uint was;
                if (claim) InterlockedCompareExchange(fold[slot].key, 0u, key, was);
                else was = fold[slot].key;
                if (was == key || (claim && was == 0u)) return slot;
                if (was == 0u) return SPINE_NONE;
                slot = (slot + 1u) & (SPINE_FOLD - 1u);
            }
            return SPINE_NONE;
        }

        void _spineCopyWords(uint64_t from, uint64_t to, uint bytes)
        {
            for (uint w = 0u; w < bytes / 4u; w++) ((uint*)to)[w] = ((uint*)from)[w];
        }
        void _spineZeroWords(uint64_t to, uint bytes)
        {
            for (uint w = 0u; w < bytes / 4u; w++) ((uint*)to)[w] = 0u;
        }
        /// Moves every column of row `from` to row `to` inside archetype `a`, and its id; the node follows.
        void _spineMoveRow(uint a, uint from, uint to)
        {
            for (uint c = 0u; c < SPINE_COMPONENTS; c++)
            {
                uint64_t col = _spineColumn(a, c);
                if (col == 0ull) continue;
                uint s = _spineStrides[c];
                _spineCopyWords(col + uint64_t(from) * s, col + uint64_t(to) * s, s);
            }
            uint id = _spineIds(a)[from] & ~SPINE_LEAVING;
            _spineIds(a)[to] = id;
            _spineNodes()[id].row = to;
        }

        /// The heap pool ran out (its error word is raised for good): playback stops moving rows.
        bool _spinePoolFailed() { return _spineWorld()->errors[SPINE_ERR_POOL] != 0u; }

        /// A pool block of at least `bytes` (a power of two): a freed one of its class, else fresh from the pool's end.
        uint _spineAllocBlock(uint bytes)
        {
            uint cls = firstbithigh(max(bytes, 16u) - 1u) + 1u;
            uint* free = _spineFreeBlocks(cls);
            uint top;
            InterlockedAdd(free[0], 0xFFFFFFFFu, top);
            if (top != 0u && top <= SPINE_FREE_PER_CLASS) return free[top];
            InterlockedAdd(free[0], 1u, top);
            uint size = 1u << cls, at;
            InterlockedAdd(_spineWorld()->poolCursor, size, at);
            if (uint64_t(at) + uint64_t(size) > SPINE_POOL_BYTES) { _spineFail(SPINE_ERR_POOL, at + size); return SPINE_NONE; }
            return at;
        }
        void _spineFreeBlock(uint block, uint bytes)
        {
            uint cls = firstbithigh(max(bytes, 16u) - 1u) + 1u;
            uint* free = _spineFreeBlocks(cls);
            uint top;
            InterlockedAdd(free[0], 1u, top);
            if (top >= SPINE_FREE_PER_CLASS) { _spineFail(SPINE_ERR_FREEBLOCKS, top + 1u); return; }
            free[top + 1u] = block;
        }

        """;
}
