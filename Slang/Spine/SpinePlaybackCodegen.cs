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
/// the key hash or created; rows are reserved and full archetypes grow (power-of-two blocks from the pool); entities
/// move (deletes free their ids); holes left behind are filled from each archetype's tail; rows that arrived are
/// compacted down; counts settle; the winning adds' values are written; relations play their own commands
/// (SpineRelations). Every phase is generated against the plan's
/// kinds and strides. All of them run in one dispatch, one workgroup of <see cref="SpinePlan.PlaybackThreads"/>
/// threads striding over what each phase reads from the world, a device barrier between phases: a dispatch costs far
/// more than the work does on the frames (most of them) that record little or nothing, and a step that records pays
/// one, not one a phase. The phases are split at the pool reserve: a reserve shortage leaves the early phases' scratch
/// and marks the playback pending, and the runner's replay after the world grows runs only the late phases.
/// </summary>
internal static class SpinePlaybackCodegen
{
    public const string Entry = "_spine_playback";

    /// <summary>
    /// The phases in run order, each a function <c>NAME_at</c> in <see cref="SpinePlaybackPasses"/>. The early phases
    /// fold the commands and gather what the playback will change; the late phases reserve the pool and apply it. A
    /// playback whose pool reserve fails keeps the early phases' scratch and runs only the late phases again after the
    /// CPU grows the world (<see cref="SpinePlaybackOver"/>).
    /// </summary>
    private static readonly (string Name, SpinePlaybackOver Over)[] EarlyPhases =
    [
        ("_spine_pb_claim", SpinePlaybackOver.Commands),
        ("_spine_pb_fold", SpinePlaybackOver.Commands),
        ("_spine_pb_strip", SpinePlaybackOver.All),
        ("_spine_pb_resolve", SpinePlaybackOver.Changes),
        ("_spine_pb_create", SpinePlaybackOver.One),
        ("_spine_pb_count", SpinePlaybackOver.Changes),
        ("_spine_pb_plan", SpinePlaybackOver.One),
        // The tree's entries are gathered before anything changes; its blocks are reserved with the archetypes' below.
        ("_spine_pb_tree_plan", SpinePlaybackOver.All),
    ];

    private static readonly (string Name, SpinePlaybackOver Over)[] LatePhases =
    [
        ("_spine_pb_reserve", SpinePlaybackOver.One),
        ("_spine_pb_grow", SpinePlaybackOver.Touched),
        ("_spine_pb_copy", SpinePlaybackOver.EachTouched),
        ("_spine_pb_move", SpinePlaybackOver.Changes),
        ("_spine_pb_holes", SpinePlaybackOver.Changes),
        ("_spine_pb_fill", SpinePlaybackOver.Tails),
        ("_spine_pb_compact", SpinePlaybackOver.Changes),
        ("_spine_pb_settle", SpinePlaybackOver.Touched),
        ("_spine_pb_tree_apply", SpinePlaybackOver.All),
        ("_spine_pb_values", SpinePlaybackOver.Commands),
        ("_spine_pb_relations", SpinePlaybackOver.All),
        ("_spine_pb_clear", SpinePlaybackOver.All),
        ("_spine_pb_end", SpinePlaybackOver.One),
    ];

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
        int threads = SpinePlan.PlaybackThreads;
        void AppendPhases(string function, (string Name, SpinePlaybackOver Over)[] phases)
        {
            source.Append($"void {function}(uint t)\n{{\n");
            foreach ((string name, SpinePlaybackOver over) in phases)
            {
                source.Append(over switch
                {
                    SpinePlaybackOver.One => $"    if (t == 0u) {name}_at();\n",
                    SpinePlaybackOver.Touched => $"    for (uint g = t; g < _spinePbTouched(); g += {threads}u) {name}_at(g);\n",
                    SpinePlaybackOver.EachTouched => $"    for (uint g = 0u; g < _spinePbTouched(); g++) {name}_at(t, {threads}u, g);\n",
                    SpinePlaybackOver.All => $"    {name}_at(t);\n",
                    _ => $"    for (uint i = t; i < {Count(over)}; i += {threads}u) {name}_at(i);\n",
                });
                source.Append("    DeviceMemoryBarrierWithGroupSync();\n");
            }
            source.Append("}\n");
        }
        AppendPhases("_spinePbEarly", EarlyPhases);
        AppendPhases("_spinePbLate", LatePhases);
        source.Append("void _spinePlaybackRun(uint t)\n{\n");
        // The heap pool ran out: the previous playback kept its command stream, values and scratch for the replay
        // once the CPU grows the world; nothing else touches the world while the word is up.
        source.Append("    if (_spinePoolFailed()) return;\n");
        source.Append("    SpineWorldMeta* w = _spineWorld();\n");
        // A pending playback already folded its commands and tree entries in an earlier frame: only its late phases
        // run now (reserve against the grown pool through to the clear and the end). Its events use the stored step.
        source.Append("    if (w->playbackPending != 0u)\n    {\n        _spinePbLate(t);\n");
        if (batchedArgs > 0)
            source.Append($"        if (!_spinePoolFailed() && t % {SpinePlan.ArgsAllThreads}u == 0u) for (uint s = t / {SpinePlan.ArgsAllThreads}u; s < {batchedArgs}u; s += {threads / SpinePlan.ArgsAllThreads}u) _spineArgsAll(s);\n");
        source.Append("        return;\n    }\n");
        // Nothing recorded (most steps, most frames): nothing to change, only the counters to settle.
        source.Append("    if (_spinePbCommands() == 0u) { if (t == 0u) _spine_pb_end_at(); return; }\n");
        source.Append("    _spinePbEarly(t);\n");
        source.Append("    _spinePbLate(t);\n");
        if (batchedArgs > 0)
            source.Append($"    if (!_spinePoolFailed() && t % {SpinePlan.ArgsAllThreads}u == 0u) for (uint s = t / {SpinePlan.ArgsAllThreads}u; s < {batchedArgs}u; s += {threads / SpinePlan.ArgsAllThreads}u) _spineArgsAll(s);\n");
        return source.Append("}\n").ToString();
    }

    /// <summary>The playback entry: <see cref="Functions"/> on one workgroup.</summary>
    public static string Source(int batchedArgs, SpineSlots slots) => Functions(batchedArgs, slots) +
        $"[shader(\"compute\")] [numthreads({SpinePlan.PlaybackThreads}, 1, 1)]\nvoid {Entry}(uint3 _gid : SV_GroupThreadID)\n{{\n{SpineAbi.Enter}\n    _spinePlaybackRun(_gid.x);\n}}\n";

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

        /// The heap pool's capacity now: the plan's at first, grown by the CPU after the word above is read back.
        uint _spinePoolBytes() { return _spineWorld()->poolBytes; }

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
            if (uint64_t(at) + uint64_t(size) > uint64_t(_spinePoolBytes())) { _spineFail(SPINE_ERR_POOL, at + size); return SPINE_NONE; }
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
