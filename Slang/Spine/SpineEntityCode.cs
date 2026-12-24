namespace Xanadu.Slang.Spine;

/// <summary>
/// The Slang every system reads entities and records changes with. Slang and the driver paste each of these where it is
/// used, hundreds of times in one program, and take time by the instruction: each does its work in one straight run (an
/// id past the end reads the last entity's place and drops what it read), and what can be checked once a playback, for
/// every command it plays (<c>_spine_pb_claim</c>, <c>_spine_pb_end</c>), isn't checked here.
/// </summary>
internal static class SpineEntityCode
{
    /// <summary>A thread's commands are told apart by a count of this many bits, the thread's index by 24 more.</summary>
    public const int StatementBits = 19;

    /// <summary>Reading: whether a handle is live, what kinds it has, where its components are.</summary>
    public static string Reads() => """
        SpineNode* _spineNodeOf(uint id) { return _spineNodes() + min(id, SPINE_ENTITIES - 1u); }
        /// Where an entity is: its archetype (SPINE_NONE when it is in none, or the handle's id was given to another since)
        /// and its row there. Holds for the whole step: entities move in playback (SpineLookups).
        struct SpinePlace { uint arch; uint row; };
        SpinePlace _spinePlaceOf(uint id)
        {
            SpineNode n = *_spineNodeOf(id);
            SpinePlace p;
            p.arch = select(id < SPINE_ENTITIES, n.arch, SPINE_NONE);
            p.row = n.row;
            return p;
        }
        SpinePlace _spinePlaceOf(Entity e)
        {
            SpineNode n = *_spineNodeOf(e.id);
            SpinePlace p;
            p.arch = select(and(e.id < SPINE_ENTITIES, n.rev == e.gen), n.arch, SPINE_NONE);
            p.row = n.row;
            return p;
        }
        uint _spineArchOf(uint id) { return _spinePlaceOf(id).arch; }
        uint _spineArchOf(Entity e) { return _spinePlaceOf(e).arch; }
        bool _spineAlive(uint id) { return _spineArchOf(id) != SPINE_NONE; }
        /// The handle names an entity whose id hasn't been reused: its revision matches, alive or not.
        bool _spineSame(Entity e) { return and(e.id < SPINE_ENTITIES, _spineNodeOf(e.id)->rev == e.gen); }
        /// The handle names a live entity: its revision matches and it has an archetype.
        bool _spineLive(Entity e) { return _spineArchOf(e) != SPINE_NONE; }
        /// Whether `e` is there: not none, and not deleted since.
        bool isAlive(Entity e) { return _spineLive(e); }

        /// Whether a key has `kind`: a component's or a tag's bit, or, by a prefab's mark (SpineKinds: the top bit, how many
        /// numbers follow its own, its own), whether the key's number is it or built on it.
        bool _spineKeyHas(uint* key, uint kind)
        {
            bool mark = (kind >> 31u) != 0u;
            uint word = key[select(mark, SPINE_KEY_PREFAB, kind >> 5u)];
            return select(mark, word - (kind & 0xFFFFu) <= ((kind >> 16u) & 0x7FFFu), ((word >> (kind & 31u)) & 1u) != 0u);
        }
        /// What a kind or a mark puts in word `w` of a key.
        uint _spineKeyWord(uint kind, uint w)
        {
            bool mark = (kind >> 31u) != 0u;
            return select(w == select(mark, SPINE_KEY_PREFAB, kind >> 5u), select(mark, kind & 0xFFFFu, 1u << (kind & 31u)), 0u);
        }
        bool _spineArchHas(uint a, uint kind) { return _spineKeyHas(_spineArch(a) + SPINE_A_KEY, kind); }
        /// Whether archetype `a` has `kind`; SPINE_NONE has none.
        bool _spineIn(uint a, uint kind) { return and(a != SPINE_NONE, _spineArchHas(select(a == SPINE_NONE, 0u, a), kind)); }
        bool _spineHasKind(uint id, uint kind) { return _spineIn(_spineArchOf(id), kind); }
        bool _spineHasKind(Entity e, uint kind) { return _spineIn(_spineArchOf(e), kind); }
        bool _spineHasKind(SpinePlace p, uint kind) { return _spineIn(p.arch, kind); }
        /// How many entities have `kind` (or were made from a prefab, by its mark), as the last playback left them.
        uint _spineCount(uint kind)
        {
            uint n = 0u;
            uint archs = min(_spineWorld()->archCount, SPINE_ARCHS);
            for (uint a = 0u; a < archs; a++)
                if (_spineArchHas(a, kind)) n += _spineArch(a)[SPINE_A_COUNT];
            return n;
        }

        /// Where a component's row is in the pool (whose size a uint holds): row `row` of archetype `a`; 0, the void
        /// (written, never read), when the archetype lacks it or is SPINE_NONE.
        uint64_t _spineRowIn(uint a, uint row, uint comp, uint stride)
        {
            uint* r = _spineArch(select(a == SPINE_NONE, 0u, a));
            uint per = r[SPINE_A_COL + comp], block = r[SPINE_A_BLOCK];
            uint at = block + r[SPINE_A_CAP] * per + row * stride;
            return uint64_t(select(or(a == SPINE_NONE, or(per == SPINE_NONE, block == SPINE_NONE)), 0u, at));
        }
        uint64_t _spineRowOf(SpinePlace p, uint comp, uint stride) { return _spineRowIn(p.arch, p.row, comp, stride); }
        uint64_t _spineRowOf(uint id, uint comp, uint stride) { return _spineRowOf(_spinePlaceOf(id), comp, stride); }
        uint64_t _spineRowOf(Entity e, uint comp, uint stride) { return _spineRowOf(_spinePlaceOf(e), comp, stride); }
        /// A component's row for entity `id`, or the void when it lacks it.
        uint64_t _spineRowAt(uint id, uint comp, uint stride) { return _spinePoolAt() + _spineRowOf(id, comp, stride); }
        /// Where component `comp`'s column of archetype `a` starts; 0 when the archetype lacks it.
        uint64_t _spineColumn(uint a, uint comp) { uint64_t at = _spineRowIn(a, 0u, comp, 0u); return select(at == 0ull, 0ull, _spinePoolAt() + at); }
        uint* _spineIds(uint a) { return (uint*)(_spinePoolAt() + uint64_t(_spineArch(a)[SPINE_A_BLOCK])); }

        /// Where an entity's components sit: its archetype, its row, the archetype's block and its capacity. A draw's corners
        /// work it out once for every pixel (SpineCorner).
        uint4 _spineHomeOf(uint id)
        {
            SpineNode n = _spineNodes()[id];
            if (n.arch == SPINE_NONE) return uint4(0u, 0u, 0u, 0u);
            uint* r = _spineArch(n.arch);
            return uint4(n.arch, n.row, r[SPINE_A_BLOCK], r[SPINE_A_CAP]);
        }
        /// A component's row for the entity whose home it is; 0 when the entity itself has none.
        uint64_t _spineHomed(uint4 home, uint comp, uint stride)
        {
            uint per = _spineArch(home.x)[SPINE_A_COL + comp];
            uint64_t at = _spinePoolAt() + uint64_t(home.z + home.w * per + home.y * stride);
            return select(per == SPINE_NONE, 0ull, at);
        }

        """;

    /// <summary>Recording (CommandBuffer): one command a structural change, folded and played back after the step.</summary>
    public static string Records() => $$"""
        static uint _spineSeqLow = 0u, _spineSeqTop = 0u, _spineSeqOps = 0xFFu;
        /// Each thread's commands are ordered by a 48-bit key, (round: 5 bits, thread: 24, statement: {{StatementBits}}): the last one per
        /// entity and kind wins. Every step starts it; only a thread that records needs its index to fit: past 24 bits its
        /// commands do nothing (op 0) but say so at playback.
        void _spineSeqStart(uint thread)
        {
            _spineSeqLow = thread << {{StatementBits}}u;
            _spineSeqTop = ((min(_spineRound, 31u) << 11u) | ((thread >> 13u) & 0x7FFu)) << 16u;
            _spineSeqOps = select(thread < (1u << 24u), 0xFFu, 0u);
        }
        void _spineRecord(uint id, uint op, uint kind, uint value)
        {
            uint i;
            InterlockedAdd(_spineWorld()->cmdCount, 1u, i);
            if (i < SPINE_CMDS) _spineCommands()[i] = uint4(id, (op & _spineSeqOps) | ((kind & 255u) << 8u) | _spineSeqTop, _spineSeqLow, value);
            _spineSeqLow++;
        }
        /// Bytes in this playback's value arena for an added component's value; SPINE_NONE when full.
        uint _spineValueAlloc(uint bytes)
        {
            uint o, size = (bytes + 15u) & ~15u;
            InterlockedAdd(_spineWorld()->valueCursor, size, o);
            return select(o + size > SPINE_VALUE_BYTES, SPINE_NONE, o);
        }
        /// Makes an entity one of prefab number `number`'s; 0: of none.
        void _spineSetPrefab(uint id, uint number) { _spineRecord(id, SPINE_OP_ADD, SPINE_PREFAB, number); }
        /// Records a kind with no value, or a prefab by its mark: an add keeps its number, a remove the mark it clears.
        void _spineRecordBare(uint id, uint op, uint kind)
        {
            bool mark = (kind >> 31u) != 0u;
            _spineRecord(id, op, select(mark, SPINE_PREFAB, kind), select(mark, select(op == SPINE_OP_ADD, kind & 0xFFFFu, kind), SPINE_NONE));
        }
        /// Adding what an entity has, or removing what a live one lacks, does nothing; anything else is recorded.
        void _spineAddTag(uint id, uint kind) { if (!_spineHasKind(id, kind)) _spineRecordBare(id, SPINE_OP_ADD, kind); }
        void _spineAddTag(Entity e, uint kind) { if (and(_spineSame(e), !_spineHasKind(e.id, kind))) _spineRecordBare(e.id, SPINE_OP_ADD, kind); }
        /// Adds a kind known only as it runs: a tag or a prefab (no bytes), or a component whose value is in the value arena already.
        void _spineAddRow(uint id, uint kind, uint bytes, uint value)
        {
            if (_spineHasKind(id, kind))
            {
                uint* from = (uint*)(_spineValuesAt() + uint64_t(value));
                uint* to = (uint*)_spineRowAt(id, kind, bytes);
                for (uint w = 0u; w < bytes / 4u; w++) to[w] = from[w];
                return;
            }
            if (bytes == 0u) _spineRecordBare(id, SPINE_OP_ADD, kind);
            else _spineRecord(id, SPINE_OP_ADD, kind, value);
        }
        bool _spineRemoves(uint a, uint kind) { return or(a == SPINE_NONE, _spineIn(a, kind)); }
        void _spineRemove(uint id, uint kind) { if (_spineRemoves(_spineArchOf(id), kind)) _spineRecordBare(id, SPINE_OP_REMOVE, kind); }
        void _spineRemove(Entity e, uint kind) { if (and(_spineSame(e), _spineRemoves(_spineArchOf(e.id), kind))) _spineRecordBare(e.id, SPINE_OP_REMOVE, kind); }
        void _spineDespawn(Entity e) { if (_spineSame(e)) _spineRecord(e.id, SPINE_OP_DELETE, 0u, SPINE_NONE); }
        // Which new entity of its step this thread's next one is, how many further on the one after it is, and an id it must have instead.
        static uint _spineSpawnNext = 0u, _spineSpawnStride = 1u, _spineSpawnGiven = SPINE_NONE;
        /// Before a step's thread does anything: its spawns are the thread-th, then one every `threads` further on, so which
        /// ids they get says nothing of which thread was first. When there may not be ids for `each` of every thread, the
        /// world is held and the step runs once there are; every thread sees the same, so none has begun.
        bool _spineSpawnStart(uint thread, uint threads, uint each)
        {
            SpineWorldMeta* w = _spineWorld();
            _spineSpawnNext = thread; _spineSpawnStride = max(threads, 1u);
            uint need = threads * each, free = w->freeTop, next = w->sequenceId;
            if (need <= free + (SPINE_ENTITIES - min(next, SPINE_ENTITIES)) || SPINE_ENTITIES >= SPINE_MOST_IDS) return true;
            _spineHold(SPINE_PB_AGAIN, SPINE_ERR_IDS, next + (need - free));
            return false;
        }
        /// This thread's spawns are the step's k-th and those after it (a loop of spawns run as threads).
        void _spineSpawnFrom(uint k) { _spineSpawnNext = k; _spineSpawnStride = 1u; }
        /// A new id at once: the v-th new entity of a step has the v-th free id from the stack's top, then those never given
        /// out. Neither moves until the playback (_spine_pb_ids), which gives back those between that nobody took. None
        /// past the world's room, which it reports.
        Entity _spineSpawnId()
        {
            if (_spineSpawnGiven != SPINE_NONE) { uint given = _spineSpawnGiven; _spineSpawnGiven = SPINE_NONE; return _spineEntityOf(given); }
            SpineWorldMeta* w = _spineWorld();
            uint v = _spineSpawnNext, free = w->freeTop, was;
            _spineSpawnNext += _spineSpawnStride;
            uint id = v < free ? _spineFreeIds()[free - 1u - v] : w->sequenceId + (v - free);
            if (id < SPINE_ENTITIES) { InterlockedMax(w->spawnEnd, v + 1u, was); InterlockedAdd(w->spawned, 1u, was); }
            else _spineFail(SPINE_ERR_IDS, id + 1u);
            return _spineEntityOf(id);
        }
        /// A new entity of nothing yet, created at playback.
        Entity _spineSpawn()
        {
            Entity e = _spineSpawnId();
            if (e.id != SPINE_NONE) _spineRecord(e.id, SPINE_OP_CREATE, 0u, SPINE_NONE);
            return e;
        }
        /// A new entity with everything it is made of, one command (SpineWholeSpawn): where its block goes in the value
        /// arena, its key and then its components in kind order; 0 when there is no room.
        uint64_t _spineSpawnWhole(Entity e, uint bytes)
        {
            if (e.id == SPINE_NONE) return 0ull;
            uint o = _spineValueAlloc(SPINE_WHOLE_KEY + bytes);
            _spineRecord(e.id, SPINE_OP_CREATE, 0u, o);
            return select(o == SPINE_NONE, 0ull, _spineValuesAt() + uint64_t(o));
        }
        /// Ids handed out so far: the CPU's range, then every GPU spawn (recycled ids reuse it).
        property uint entityCount { get { return min(_spineWorld()->sequenceId, SPINE_ENTITIES); } }

        """;
}
