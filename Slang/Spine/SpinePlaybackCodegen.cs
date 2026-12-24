using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// What one playback phase runs over: one thread, the commands, the change records, the tail rows (a thread each), the
/// touched archetypes (a thread each), the touched archetypes one after another with every thread on each, or every
/// thread at once on work that strides and waits for itself (relations).
/// </summary>
internal enum SpinePlaybackOver { One, Commands, Changes, Tails, Touched, EachTouched, All }

/// <summary>
/// Friflo's <c>CommandBuffer.Playback</c> on the GPU, run after every step
/// that records structural changes. In order: entity commands are claimed into one change record per entity; each
/// (entity, kind)'s last command wins (by its recorded order); each changed entity's target archetype is found in
/// the key hash or created; rows are reserved, in the entities' order whichever thread did what (SpinePlaybackOrder), and full archetypes grow (power-of-two blocks from the pool); entities
/// move (deletes free their ids); holes left behind are filled from each archetype's tail; rows that arrived are
/// compacted down; counts settle; the winning adds' values are written; relations play their own commands
/// (SpineRelations). Every phase is generated against the plan's
/// kinds and strides. All of them run in one dispatch, one workgroup of <see cref="SpinePlan.PlaybackThreads"/>
/// threads striding over what each phase reads from the world, a device barrier between phases: a dispatch costs far
/// more than the work does on the frames (most of them) that record little or nothing, and a step that records pays
/// one, not one a phase. Before each of its four parts a playback sees whether what that part fills has room; when not
/// it is held there (<c>_spineHold</c>), nothing lost, and the runner has it go on from that part once the CPU has made
/// the room.
/// </summary>
internal static class SpinePlaybackCodegen
{
    public const string Entry = "_spine_playback";

    /// <summary>
    /// The parts of a playback, each a stage it can be held at: its first phase raises the hold when there is no room
    /// (the fold and the change records; the change records again, for the links a despawn strips; the archetypes; the
    /// relations' rows and the heap pool), having done nothing the same phase run again would not do the same.
    /// Each phase is a function <c>NAME_at</c> in <see cref="SpinePlaybackPasses"/>.
    /// </summary>
    private static readonly (string Name, SpinePlaybackOver Over)[][] Parts =
    [
        [
            ("_spine_pb_start", SpinePlaybackOver.One),
            ("_spine_pb_claim", SpinePlaybackOver.Commands),
            ("_spine_pb_seed", SpinePlaybackOver.Commands),
            ("_spine_pb_fold", SpinePlaybackOver.Commands),
        ],
        [
            ("_spine_pb_strip", SpinePlaybackOver.All),
            ("_spine_pb_resolve", SpinePlaybackOver.Changes),
        ],
        [
            ("_spine_pb_create", SpinePlaybackOver.All),
            ("_spine_pb_count", SpinePlaybackOver.Changes),
            ("_spine_pb_plan", SpinePlaybackOver.One),
            ("_spine_pb_order", SpinePlaybackOver.All),
            // The tree's entries are gathered before anything changes; its blocks are reserved with the archetypes' below.
            ("_spine_pb_tree_plan", SpinePlaybackOver.All),
        ],
        [
            ("_spine_pb_room", SpinePlaybackOver.All),
            ("_spine_pb_grow", SpinePlaybackOver.Touched),
            ("_spine_pb_copy", SpinePlaybackOver.EachTouched),
            ("_spine_pb_ids", SpinePlaybackOver.All),
            ("_spine_pb_move", SpinePlaybackOver.Changes),
            ("_spine_pb_fill", SpinePlaybackOver.Tails),
            ("_spine_pb_compact", SpinePlaybackOver.Changes),
            ("_spine_pb_settle", SpinePlaybackOver.Touched),
            ("_spine_pb_tree_apply", SpinePlaybackOver.All),
            ("_spine_pb_values", SpinePlaybackOver.Commands),
            ("_spine_pb_relations", SpinePlaybackOver.All),
            ("_spine_pb_clear", SpinePlaybackOver.All),
            ("_spine_pb_end", SpinePlaybackOver.One),
        ],
    ];

    /// <summary>The stages a playback is held at: the parts it goes on from, counted from 1 (0: nothing is held).</summary>
    public const int StartStage = 1, StripStage = 2, CreateStage = 3, RoomStage = 4;

    /// <summary>
    /// Playback as a function of its thread, <c>_spinePlaybackRun(t)</c>, for one workgroup of
    /// <see cref="SpinePlan.PlaybackThreads"/>: the helpers, every phase's function, then the phases in turn and, the
    /// world changed, the <paramref name="batchedArgs"/> batched systems' args again (SpineDispatch.Batched). A fused run
    /// (SpineFusedCodegen) calls it from its first workgroup.
    /// </summary>
    public static string Functions(int batchedArgs, SpineSlots slots)
    {
        var source = new StringBuilder(Helpers());
        foreach ((string _, string body) in SpinePlaybackPasses.Bodies(slots))
            source.Append(body).Append('\n');
        source.Append(SpineTreePlayback.Functions());
        const int threads = SpinePlan.PlaybackThreads;
        source.Append("void _spinePlaybackRun(uint t)\n{\n    if (_spineHeld()) return;\n");
        // A held playback goes on from its stage, in a later frame, under the step it was recorded in.
        source.Append("    uint stage = _spineWorld()->playbackPending;\n");
        // Nothing recorded (most steps, most frames): nothing to change, only the counters to settle.
        source.Append("    if (stage == 0u && _spinePbCommands() == 0u) { if (t == 0u) _spine_pb_end_at(); return; }\n");
        source.Append("    DeviceMemoryBarrierWithGroupSync();\n");
        for (int part = 0; part < Parts.Length; part++)
        {
            source.Append($"    if (stage <= {part + 1}u)\n    {{\n");
            for (int k = 0; k < Parts[part].Length; k++)
            {
                (string name, SpinePlaybackOver over) = Parts[part][k];
                source.Append(over switch
                {
                    SpinePlaybackOver.One => $"        if (t == 0u) {name}_at();\n",
                    SpinePlaybackOver.Touched => $"        for (uint g = t; g < _spinePbTouched(); g += {threads}u) {name}_at(g);\n",
                    SpinePlaybackOver.EachTouched => $"        for (uint g = 0u; g < _spinePbTouched(); g++) {name}_at(t, {threads}u, g);\n",
                    SpinePlaybackOver.All => $"        {name}_at(t);\n",
                    _ => $"        for (uint i = t; i < {Count(over)}; i += {threads}u) {name}_at(i);\n",
                });
                source.Append("        DeviceMemoryBarrierWithGroupSync();\n");
                if (k == 0)
                    source.Append("        if (_spineHeld()) return;\n");
            }
            source.Append("    }\n");
        }
        if (batchedArgs > 0)
            source.Append($"    if (t % {SpinePlan.ArgsAllThreads}u == 0u) for (uint s = t / {SpinePlan.ArgsAllThreads}u; s < {batchedArgs}u; s += {threads / SpinePlan.ArgsAllThreads}u) _spineArgsAll(s);\n");
        return source.Append("}\n").ToString();
    }

    /// <summary>The playback entry: <see cref="Functions"/> on one workgroup.</summary>
    public static string Source(int batchedArgs, SpineSlots slots) => Functions(batchedArgs, slots) +
        $"[shader(\"compute\")] [numthreads({SpinePlan.PlaybackThreads}, 1, 1)]\nvoid {Entry}(uint3 _gid : SV_GroupThreadID)\n{{\n{SpineAbi.Enter}\n{SpineLaps.Begin("playback")}\n    _spinePlaybackRun(_gid.x);\n}}\n";

    private static string Count(SpinePlaybackOver over) => over switch
    {
        SpinePlaybackOver.Commands => "_spinePbCommands()",
        SpinePlaybackOver.Changes => "_spinePbChanges()",
        _ => "_spineWorld()->holeTotal",
    };

    private static string Helpers() => $$"""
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
        /// A new archetype for `key` (one thread at a time), SPINE_NONE when there is no room for its record: its columns' offsets a row of capacity, in kind order.
        uint _spineMakeArch(uint* key)
        {
            uint a = _spineWorld()->archCount;
            if (a >= SPINE_ARCHS) return SPINE_NONE;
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
            for (uint n = 0u; n < SPINE_NOTES; n++)
            {
                uint code = _spineNoteCodes[n];
                bool has = code == 0u || ((key[(code / 2u - 1u) >> 5u] >> ((code / 2u - 1u) & 31u)) & 1u) != 0u;
                r[SPINE_A_NOTE + n] = has ? at : SPINE_NONE;
                if (has) at += 4u;
            }
            r[SPINE_A_ROWBYTES] = at;
            uint* hash = _spineArchHash();
            uint slot = _spineKeyHash(key) & (SPINE_HASH - 1u);
            while (hash[slot] != 0u) slot = (slot + 1u) & (SPINE_HASH - 1u);
            hash[slot] = a + 1u;
            return a;
        }

        /// The fold slot of (entity, kind), claimed when `claim`; SPINE_NONE when absent or the fold is full.
        uint _spineFoldSlot(uint id, uint kind, bool claim) { return _spineFoldKeySlot(((id << 8u) | (kind & 255u)) + 1u, claim); }
        /// The fold slot of a key (an entity and kind's, or an entity's tree slot: SpineTreePlayback).
        uint _spineFoldKeySlot(uint key, bool claim)
        {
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
        /// A component's row, whose stride and place are whole uint4s.
        void _spineCopyRow(uint64_t from, uint64_t to, uint stride)
        {
            for (uint w = 0u; w < stride / 16u; w++) ((uint4*)to)[w] = ((uint4*)from)[w];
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
            for (uint n = 0u; n < SPINE_NOTES; n++) if (_spineNoteIs(a, n)) *_spineNoteAt(a, to, n) = *_spineNoteAt(a, from, n);
            uint id = _spineIds(a)[from] & ~SPINE_LEAVING;
            _spineIds(a)[to] = id;
            _spineNodes()[id].row = to;
        }

        /// The class of a block of at least `bytes`: a power of two, 16 bytes at least (as _spineAllocBlock takes it).
        uint _spineBlockClass(uint bytes) { return firstbithigh(max(bytes, 16u) - 1u) + 1u; }

        /// A pool block of at least `bytes` (a power of two): a freed one of its class, else fresh from the pool's end.
        uint _spineAllocBlock(uint bytes)
        {
            uint cls = _spineBlockClass(bytes);
            uint* free = _spineFreeBlocks(cls);
            uint top;
            InterlockedAdd(free[0], 0xFFFFFFFFu, top);
            if (top != 0u && top <= SPINE_FREE_PER_CLASS) return free[top];
            InterlockedAdd(free[0], 1u, top);
            uint size = 1u << cls, at;
            InterlockedAdd(_spineWorld()->poolCursor, size, at);
            if (uint64_t(at) + uint64_t(size) > uint64_t(_spineFrame.poolBytes)) { _spineFail(SPINE_ERR_POOL, at + size); return SPINE_NONE; }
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
