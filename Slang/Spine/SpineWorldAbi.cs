using System.Linq;
using System.Collections.Generic;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The archetype world's part of the shared header: the node table and archetype records
/// in the world buffer (<see cref="SpineWorldLayout"/>), column addressing, the command stream systems record
/// structural changes into, spawning from the free-id stack, and every kind's accessors (<c>get/has/at/set</c>).
/// A value written to a component an entity already has goes in place at once, as Friflo's direct
/// <c>AddComponent</c> on an existing component does; only changes of shape are recorded and wait for playback.
/// An <c>Entity</c> handle carries its id and revision: a stale handle (dead, or an id reused since) behaves as a
/// missing entity through any accessor — <c>has</c> is false, <c>get</c> its default, <c>at</c> the void pointer, and
/// <c>set</c>, <c>add Tag</c>, <c>remove</c> and <c>despawn</c> do nothing.
/// </summary>
internal static class SpineWorldAbi
{
    // Archetype record words (SpineWorldLayout.ArchWords).
    public const int ACount = 0, ACap = 1, ABlock = 2, ARowBytes = 3, AIn = 4, AOut = 5, AHoleBase = 6, AHoleClaim = 7,
        AFill = 8, AOldBlock = 9, AOldCap = 10, AFlags = 11, AKey = 12;

    // Change record words (SpineWorldLayout.ChangeWords).
    public const int CId = 0, COld = 1, CFlags = 2, CTarget = 3, CSlot = 4, CRow = 5, CKey = 6;

    // Command ops (low byte of a command's second word; the kind sits above it). A relation's add and remove keep the
    // relation's ordinal as their kind (SpineRelations).
    public const int OpCreate = 1, OpDelete = 2, OpAdd = 3, OpRemove = 4, OpRelAdd = 5, OpRelRemove = 6;

    // Change flags.
    public const int FCreate = 1, FDelete = 2, FMoves = 4, FAlive = 8;

    /// <summary>Marks a row's entity id as leaving its archetype during playback.</summary>
    public const uint Leaving = 0x80000000u;

    public static string Header(SpineWorldLayout layout, SpineLink link)
    {
        var sb = new StringBuilder(16384);
        sb.Append(layout.Constants(link));
        sb.AppendLine($$"""
            static const uint SPINE_NONE = 0xFFFFFFFFu;
            static const uint SPINE_A_COUNT = {{ACount}}u, SPINE_A_CAP = {{ACap}}u, SPINE_A_BLOCK = {{ABlock}}u, SPINE_A_ROWBYTES = {{ARowBytes}}u;
            static const uint SPINE_A_IN = {{AIn}}u, SPINE_A_OUT = {{AOut}}u, SPINE_A_HOLEBASE = {{AHoleBase}}u, SPINE_A_HOLECLAIM = {{AHoleClaim}}u;
            static const uint SPINE_A_FILL = {{AFill}}u, SPINE_A_OLDBLOCK = {{AOldBlock}}u, SPINE_A_OLDCAP = {{AOldCap}}u, SPINE_A_FLAGS = {{AFlags}}u;
            static const uint SPINE_A_KEY = {{AKey}}u, SPINE_A_COL = {{AKey}}u + SPINE_KEY_WORDS;
            static const uint SPINE_C_ID = {{CId}}u, SPINE_C_OLD = {{COld}}u, SPINE_C_FLAGS = {{CFlags}}u, SPINE_C_TARGET = {{CTarget}}u;
            static const uint SPINE_C_SLOT = {{CSlot}}u, SPINE_C_ROW = {{CRow}}u, SPINE_C_KEY = {{CKey}}u;
            static const uint SPINE_OP_CREATE = {{OpCreate}}u, SPINE_OP_DELETE = {{OpDelete}}u, SPINE_OP_ADD = {{OpAdd}}u, SPINE_OP_REMOVE = {{OpRemove}}u;
            static const uint SPINE_OP_REL_ADD = {{OpRelAdd}}u, SPINE_OP_REL_REMOVE = {{OpRelRemove}}u;
            static const uint SPINE_F_CREATE = {{FCreate}}u, SPINE_F_DELETE = {{FDelete}}u, SPINE_F_MOVES = {{FMoves}}u, SPINE_F_ALIVE = {{FAlive}}u;
            static const uint SPINE_PB_START = {{SpinePlaybackCodegen.StartStage}}u, SPINE_PB_STRIP = {{SpinePlaybackCodegen.StripStage}}u;
            static const uint SPINE_PB_CREATE = {{SpinePlaybackCodegen.CreateStage}}u, SPINE_PB_ROOM = {{SpinePlaybackCodegen.RoomStage}}u;
            static const uint SPINE_WHOLE_KEY = (SPINE_KEY_WORDS * 4u + 15u) & ~15u;
            static const uint SPINE_LEAVING = 0x{{Leaving:X8}}u;

            struct SpineNode { uint arch; uint row; uint rev; };

            uint64_t _spineWorldBase() { {{SpineAbi.SlotAddr(SpinePlan.WorldSlot)}} return _a; }
            /// The entity tables, each an entry an id: the nodes, the tree's rows, the free ids, the changes.
            uint64_t _spineEntityTables() { {{SpineAbi.SlotAddr(SpinePlan.EntitiesSlot)}} return _a; }
            SpineNode* _spineNodes() { return (SpineNode*)_spineEntityTables(); }
            uint* _spineFreeIds() { return (uint*)(_spineEntityTables() + uint64_t({{SpineWorldLayout.NodeBytes + SpineWorldLayout.TreeRowBytes}}u * _spineFrame.ids)); }
            uint* _spineChangeOf() { return (uint*)(_spineEntityTables() + uint64_t({{SpineWorldLayout.NodeBytes + SpineWorldLayout.TreeRowBytes + 4}}u * _spineFrame.ids)); }
            uint* _spineArch(uint a) { {{SpineAbi.SlotAddr(SpinePlan.ArchsSlot)}} return (uint*)_a + a * SPINE_ARCH_WORDS; }
            uint* _spineArchHash() { return (uint*)(_spineWorldBase() + SPINE_AT_ARCH_HASH); }
            uint4* _spineCommands() { {{SpineAbi.SlotAddr(SpinePlan.CommandsSlot)}} return (uint4*)_a; }
            /// A fold slot: its (entity, kind) key, and the latest order key (+ 1) of the commands aimed at it.
            struct SpineFoldEntry { uint key; uint pad; uint64_t seq; };
            uint64_t _spineFoldBase() { {{SpineAbi.SlotAddr(SpinePlan.FoldSlot)}} return _a; }
            SpineFoldEntry* _spineFold() { return (SpineFoldEntry*)_spineFoldBase(); }
            /// A command's order key: its top 16 bits ride above op and kind.
            uint64_t _spineCmdSeq(uint4 cmd) { return (uint64_t(cmd.y >> 16u) << 32u) | uint64_t(cmd.z); }
            /// A playback's lists of changed entities: a record each, then the misses, the holes and the tree's deletes, a word each.
            uint* _spineChange(uint c) { {{SpineAbi.SlotAddr(SpinePlan.ChangesSlot)}} return (uint*)_a + c * SPINE_CHANGE_WORDS; }
            uint* _spineMisses() { return _spineChange(SPINE_CHANGES); }
            uint* _spineHoles() { return _spineMisses() + SPINE_CHANGES; }
            uint* _spineTreeDeletes() { return _spineHoles() + SPINE_CHANGES; }
            uint* _spineTouchedTargets() { return (uint*)(_spineWorldBase() + SPINE_AT_TOUCHED_TARGETS); }
            uint* _spineFreeBlocks(uint cls) { return (uint*)(_spineWorldBase() + SPINE_AT_FREE_BLOCKS) + cls * (SPINE_FREE_PER_CLASS + 1u); }
            uint* _spineQuery(uint q) { return (uint*)(_spineWorldBase() + SPINE_AT_QUERIES) + q * SPINE_QUERY_WORDS; }
            uint64_t _spineValuesAt() { {{SpineAbi.SlotAddr(SpinePlan.ValuesSlot)}} return _a; }
            uint64_t _spinePoolAt() { return _spineWorldBase() + SPINE_AT_POOL; }

            /// Raises a cap's error word (SpineWorldCap) to at least what was asked for; the CPU reads it back and throws.
            void _spineFail(uint cap, uint requested) { uint was; InterlockedMax(_spineWorld()->errors[cap], requested, was); }
            /// A playback has no room for what it is about to do: it is kept, to go on from `stage`, and the world stands still
            /// until the CPU has made the room.
            void _spineHold(uint stage, uint cap, uint requested)
            {
                SpineWorldMeta* w = _spineWorld();
                _spineFail(cap, requested);
                if (w->playbackPending == 0u) { w->playbackStep = _spineStep; w->playbackRound = _spineRound; }
                w->playbackPending = stage;
                w->held = 1u;
            }
            bool _spineHeld() { return _spineWorld()->held != 0u; }

            bool _spineArchHas(uint a, uint kind) { return ((_spineArch(a)[SPINE_A_KEY + (kind >> 5u)] >> (kind & 31u)) & 1u) != 0u; }
            /// How many entities have `kind` (a component's or a tag's bit), as the last playback left them.
            uint _spineCount(uint kind)
            {
                uint n = 0u;
                uint archs = min(_spineWorld()->archCount, SPINE_ARCHS);
                for (uint a = 0u; a < archs; a++)
                    if (_spineArchHas(a, kind)) n += _spineArch(a)[SPINE_A_COUNT];
                return n;
            }
            bool _spineAlive(uint id) { return id < SPINE_ENTITIES && _spineNodes()[id].arch != SPINE_NONE; }
            /// The handle names an entity whose id hasn't been reused: its revision matches, alive or not.
            bool _spineSame(Entity e) { return e.id < SPINE_ENTITIES && _spineNodes()[e.id].rev == e.gen; }
            /// The handle names a live entity: its revision matches and it has an archetype.
            bool _spineLive(Entity e)
            {
                if (e.id >= SPINE_ENTITIES) return false;
                SpineNode n = _spineNodes()[e.id];
                return n.arch != SPINE_NONE && n.rev == e.gen;
            }
            bool _spineHasKind(uint id, uint kind) { if (id >= SPINE_ENTITIES) return false; uint a = _spineNodes()[id].arch; return a != SPINE_NONE && _spineArchHas(a, kind); }
            /// Where component `comp`'s column of archetype `a` starts; 0 when the archetype lacks it.
            uint64_t _spineColumn(uint a, uint comp)
            {
                uint* r = _spineArch(a);
                uint per = r[SPINE_A_COL + comp];
                if (per == SPINE_NONE || r[SPINE_A_BLOCK] == SPINE_NONE) return 0ull;
                return _spinePoolAt() + uint64_t(r[SPINE_A_BLOCK]) + uint64_t(r[SPINE_A_CAP]) * uint64_t(per);
            }
            uint* _spineIds(uint a) { return (uint*)(_spinePoolAt() + uint64_t(_spineArch(a)[SPINE_A_BLOCK])); }
            /// A component's row for entity `id`, or the void (written, never read) when it lacks it.
            uint64_t _spineRowAt(uint id, uint comp, uint stride)
            {
                if (id >= SPINE_ENTITIES) return _spinePoolAt();
                SpineNode n = _spineNodes()[id];
                if (n.arch == SPINE_NONE) return _spinePoolAt();
                uint64_t c = _spineColumn(n.arch, comp);
                return c == 0ull ? _spinePoolAt() : c + uint64_t(n.row) * uint64_t(stride);
            }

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
                if (per == SPINE_NONE) return 0ull;
                return _spinePoolAt() + uint64_t(home.z) + uint64_t(home.w) * uint64_t(per) + uint64_t(home.y) * uint64_t(stride);
            }

            // ── Recording (CommandBuffer): one command a structural change, folded and played back after the step ──
            static uint64_t _spineSeq = 0ull;
            static uint _spineSeqThread = 0u;
            /// Each thread's commands are ordered by a 48-bit key, (round: 5 bits, thread: 24, statement: 19): the last one per
            /// entity and kind wins. Every step starts it; only a thread that records needs its index to fit (_spineRecord).
            void _spineSeqStart(uint thread)
            {
                _spineSeqThread = thread;
                _spineSeq = (uint64_t(min(_spineRound, 31u)) << 43u) | (uint64_t(thread & 0xFFFFFFu) << 19u);
            }
            void _spineRecord(uint id, uint op, uint kind, uint value)
            {
                if (_spineSeqThread >= (1u << 24u)) { _spineFail(SPINE_ERR_THREADS, _spineSeqThread + 1u); return; }
                if ((_spineSeq & 0x7FFFFull) == 0x7FFFFull) { _spineFail(SPINE_ERR_STATEMENTS, 0x80000u); return; }
                uint i;
                InterlockedAdd(_spineWorld()->cmdCount, 1u, i);
                if (i >= SPINE_CMDS) { _spineFail(SPINE_ERR_COMMANDS, i + 1u); return; }
                _spineCommands()[i] = uint4(id, op | ((kind & 255u) << 8u) | (uint(_spineSeq >> 32u) << 16u), uint(_spineSeq), value);
                _spineSeq++;
            }
            /// Bytes in this playback's value arena for an added component's value; SPINE_NONE when full.
            uint _spineValueAlloc(uint bytes)
            {
                uint o, size = (bytes + 15u) & ~15u;
                InterlockedAdd(_spineWorld()->valueCursor, size, o);
                if (o + size > SPINE_VALUE_BYTES) { _spineFail(SPINE_ERR_VALUES, o + size); return SPINE_NONE; }
                return o;
            }
            void _spineAddTag(uint id, uint kind) { if (_spineAlive(id) && _spineArchHas(_spineNodes()[id].arch, kind)) return; _spineRecord(id, SPINE_OP_ADD, kind, SPINE_NONE); }
            /// Adds a kind known only as it runs: a tag (no bytes), or a component whose value is in the value arena already.
            void _spineAddRow(uint id, uint kind, uint bytes, uint value)
            {
                if (_spineHasKind(id, kind))
                {
                    uint* from = (uint*)(_spineValuesAt() + uint64_t(value));
                    uint* to = (uint*)_spineRowAt(id, kind, bytes);
                    for (uint w = 0u; w < bytes / 4u; w++) to[w] = from[w];
                    return;
                }
                _spineRecord(id, SPINE_OP_ADD, kind, bytes == 0u ? SPINE_NONE : value);
            }
            void _spineAddTag(Entity e, uint kind) { if (_spineSame(e)) _spineAddTag(e.id, kind); }
            /// Removing what a live entity lacks does nothing at once; anything else is recorded.
            void _spineRemove(uint id, uint kind) { if (_spineAlive(id) && !_spineArchHas(_spineNodes()[id].arch, kind)) return; _spineRecord(id, SPINE_OP_REMOVE, kind, SPINE_NONE); }
            void _spineRemove(Entity e, uint kind) { if (_spineSame(e)) _spineRemove(e.id, kind); }
            void _spineDespawn(Entity e) { if (_spineSame(e)) _spineRecord(e.id, SPINE_OP_DELETE, 0u, SPINE_NONE); }
            /// Takes n ids at once, from one thread: the free stack's top and the sequence's next as they were (_spineIdsFrom).
            uint2 _spineTakeIds(uint n)
            {
                uint top = min(_spineWorld()->freeTop, SPINE_ENTITIES), next = _spineWorld()->sequenceId, free = min(top, n);
                _spineWorld()->freeTop = top - free;
                _spineWorld()->sequenceId = next + (n - free);
                return uint2(top, next);
            }
            static uint2 _spineTaken = uint2(0u, 0u);
            static uint _spineTakenNext = SPINE_NONE;
            /// This thread's spawns are the taken ids from the k-th on: the ones as many _spineSpawn calls would have given.
            void _spineIdsFrom(uint2 taken, uint k) { _spineTaken = taken; _spineTakenNext = k; }
            /// A new id at once: a taken one, else the free stack's, else the sequence's.
            Entity _spineSpawnId()
            {
                uint id = SPINE_NONE, top;
                if (_spineTakenNext != SPINE_NONE)
                {
                    uint k = _spineTakenNext++;
                    id = k < _spineTaken.x ? _spineFreeIds()[_spineTaken.x - 1u - k] : _spineTaken.y + (k - _spineTaken.x);
                }
                else
                {
                    InterlockedAdd(_spineWorld()->freeTop, 0xFFFFFFFFu, top);
                    if (top == 0u || top > SPINE_ENTITIES) InterlockedAdd(_spineWorld()->freeTop, 1u, top);
                    else id = _spineFreeIds()[top - 1u];
                    if (id == SPINE_NONE) InterlockedAdd(_spineWorld()->sequenceId, 1u, id);
                }
                if (id >= SPINE_ENTITIES) { _spineFail(SPINE_ERR_IDS, id + 1u); return ENTITY_NONE; }
                Entity e = { id, _spineNodes()[id].rev };
                return e;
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
                return o == SPINE_NONE ? 0ull : _spineValuesAt() + uint64_t(o);
            }
            /// Ids handed out so far: the CPU's range, then every GPU spawn (recycled ids reuse it).
            property uint entityCount { get { return min(_spineWorld()->sequenceId, SPINE_ENTITIES); } }
            """);
        sb.AppendLine(SpineTree.Header());
        sb.AppendLine("Entity entityOf(uint id) { return _spineEntityOf(id); }");
        return sb.ToString();
    }

    /// <summary>
    /// A component's accessors (in its unit's module), its kind a link constant. Its stride is what Slang pointers step
    /// by (<see cref="SpineAbi.SizeOf"/>), the same the reflected layout reports.
    /// </summary>
    public static void Component(StringBuilder sb, SpineComponentSlot c, SpineIndexSlot? indexed, bool links)
    {
        string n = c.Name;
        string kind = $"_spineCompBit_{n}";
        // A row's stride keeps every row 16-aligned: Slang loads and stores a uint4 through a pointer as if aligned,
        // so a row 8 bytes off 16 lands its vectors 8 bytes early, and the playback's word copy moves them shifted.
        sb.AppendLine($"static const uint _spineStride_{n} = ({SpineAbi.SizeOf(n)} + 15u) & ~15u;");
        AppendHas(sb, n, kind);
        sb.AppendLine($"{n}* _spineAt_{n}(uint id) {{ return ({n}*)_spineRowAt(id, {kind}, _spineStride_{n}); }}");
        sb.AppendLine($"{n}* _spineAt_{n}(Entity e) {{ return _spineHas_{n}(e) ? _spineAt_{n}(e.id) : ({n}*)_spinePoolAt(); }}");
        sb.AppendLine($"{n} _spineGet_{n}(uint id) {{ return _spineHas_{n}(id) ? *_spineAt_{n}(id) : ({n})0; }}");
        sb.AppendLine($"{n} _spineGet_{n}(Entity e) {{ return _spineHas_{n}(e) ? *_spineAt_{n}(e.id) : ({n})0; }}");
        if (indexed is null)
        {
            sb.AppendLine($$"""
                void _spineSet_{{n}}(uint id, {{n}} v)
                {
                    if (_spineHas_{{n}}(id)) { *_spineAt_{{n}}(id) = v; return; }
                    uint o = _spineValueAlloc({{SpineAbi.SizeOf(n)}});
                    if (o == SPINE_NONE) return;
                    *({{n}}*)(_spineValuesAt() + uint64_t(o)) = v;
                    _spineRecord(id, SPINE_OP_ADD, {{kind}}, o);
                }
                """);
        }
        else
        {
            // An indexed component's setter marks its index dirty when the indexed field changes (SpineIndexBuild).
            string field = c.IndexField!;
            string compare = c.Index == XSlang.ComponentIndexKind.Link
                ? $"p->{field}.id != v.{field}.id"
                : $"p->{field} != v.{field}";
            sb.AppendLine($$"""
                void _spineSet_{{n}}(uint id, {{n}} v)
                {
                    if (_spineHas_{{n}}(id))
                    {
                        {{n}}* p = _spineAt_{{n}}(id);
                        if ({{compare}}) _spineIndexMark_{{indexed.Name}}();
                        *p = v;
                        return;
                    }
                    _spineIndexMark_{{indexed.Name}}();
                    uint o = _spineValueAlloc({{SpineAbi.SizeOf(n)}});
                    if (o == SPINE_NONE) return;
                    *({{n}}*)(_spineValuesAt() + uint64_t(o)) = v;
                    _spineRecord(id, SPINE_OP_ADD, {{kind}}, o);
                }
                """);
        }
        sb.AppendLine($"void _spineSet_{n}(Entity e, {n} v) {{ if (_spineSame(e)) _spineSet_{n}(e.id, v); }}");
        // An entity's value of a component, else its material's, else its theme's (what fragments read).
        sb.Append($"{n} _spineRead_{n}(Entity e) {{ if (!_spineLive(e)) return ({n})0; if (_spineHas_{n}(e.id)) return *_spineAt_{n}(e.id); ");
        if (links)
            sb.Append($"if (_spineHas_{SpineLinks.Material}(e.id)) {{ uint m = _spineAt_{SpineLinks.Material}(e.id)->target.id; if (_spineHas_{n}(m)) return *_spineAt_{n}(m); }} " +
                $"if (_spineHas_{SpineLinks.Theme}(e.id)) {{ uint t = _spineAt_{SpineLinks.Theme}(e.id)->target.id; if (_spineHas_{n}(t)) return *_spineAt_{n}(t); }} ");
        sb.AppendLine($"return ({n})0; }}");
        // The same for a pixel, where it is: its entity's own by its home, else its material's or its theme's.
        sb.Append($"{n}* _spineSeen_{n}(Entity e, uint4 home) {{ uint64_t own = _spineHomed(home, {kind}, _spineStride_{n}); if (own != 0ull) return ({n}*)own; ");
        if (links)
            sb.Append($"if (_spineHas_{SpineLinks.Material}(e.id)) {{ uint m = _spineAt_{SpineLinks.Material}(e.id)->target.id; if (_spineHas_{n}(m)) return _spineAt_{n}(m); }} " +
                $"if (_spineHas_{SpineLinks.Theme}(e.id)) {{ uint t = _spineAt_{SpineLinks.Theme}(e.id)->target.id; if (_spineHas_{n}(t)) return _spineAt_{n}(t); }} ");
        sb.AppendLine($"return ({n}*)_spinePoolAt(); }}");
    }

    /// <summary>A tag's <c>has</c> (in its unit's module), its kind a link constant.</summary>
    public static void Tag(StringBuilder sb, string n) => AppendHas(sb, n, $"_spineTagBit_{n}");

    /// <summary>
    /// The plan's tables over every component kind (in the plan module): strides, the CPU's defaults and the CPU's
    /// writes, which go by a kind only known when the frame runs.
    /// </summary>
    public static string Tables(SpineSlots slots)
    {
        var sb = new StringBuilder(4096);
        var strides = slots.Components.Select(c => $"_spineStride_{c.Name}").DefaultIfEmpty("0u").ToList();
        sb.AppendLine($"static const uint _spineStrides[{strides.Count}] = {{ {string.Join(", ", strides)} }};");
        sb.AppendLine($"static const uint _spineComponentKinds = {slots.Components.Count}u;");
        sb.AppendLine(CpuDefault(slots));
        sb.AppendLine(CpuWrite(slots));
        return sb.ToString();
    }

    /// <summary>
    /// One record of the CPU's (<see cref="SpineCpuComponents"/>): a component's words written as <c>_spineSet</c> writes
    /// a value (in place when the entity has it, else recorded), a tag added, or a kind removed. A value's words follow
    /// a mask of which ones the CPU set: the rest keep what the row holds, or the component's defaults for a new one.
    /// </summary>
    private static string CpuWrite(SpineSlots slots)
    {
        string mark = slots.Indexes.Any(i => i.ComponentKind >= 0) ? "_spineIndexMarkKind(kind); " : "";
        return $$"""
            void _spineCpuWrite(uint id, uint kind, uint op, uint* words, uint count)
            {
                if (op == SPINE_OP_REMOVE) { {{mark}}_spineRemove(id, kind); return; }
                if (kind >= _spineComponentKinds) { _spineAddTag(id, kind); return; }
                uint stride = _spineStrides[kind];
                uint n = min(count, stride / 4u);
                uint* vals = words + (count + 31u) / 32u;
                uint* row;
                uint o = SPINE_NONE;
                bool changed = false;
                if (_spineHasKind(id, kind))
                    row = (uint*)_spineRowAt(id, kind, stride);
                else
                {
                    o = _spineValueAlloc(stride);
                    if (o == SPINE_NONE) return;
                    row = (uint*)(_spineValuesAt() + uint64_t(o));
                    _spineCpuDefault(kind, uint64_t(row));
                    changed = true;
                }
                for (uint k = 0u; k < n; k++)
                    if (((words[k >> 5u] >> (k & 31u)) & 1u) != 0u && row[k] != vals[k]) { row[k] = vals[k]; changed = true; }
                if (changed) { {{mark}}}
                if (o != SPINE_NONE) _spineRecord(id, SPINE_OP_ADD, kind, o);
            }
            """;
    }

    /// <summary>Writes a component's defaults (its fields' <c>= value</c>s, the rest zero) at an address, by kind.</summary>
    private static string CpuDefault(SpineSlots slots)
    {
        var sb = new StringBuilder("void _spineCpuDefault(uint kind, uint64_t at)\n{\n    switch (kind)\n    {\n");
        foreach (SpineComponentSlot c in slots.Components)
            sb.AppendLine($"    case {c.Kind}u: {{ {c.Name} d = {{}}; *({c.Name}*)at = d; return; }}");
        sb.AppendLine("    default: return;\n    }\n}");
        return sb.ToString();
    }

    private static void AppendHas(StringBuilder sb, string name, string kind)
    {
        sb.AppendLine($"bool _spineHas_{name}(uint id) {{ return _spineHasKind(id, {kind}); }}");
        sb.AppendLine($"bool _spineHas_{name}(Entity e) {{ return _spineLive(e) && _spineHasKind(e.id, {kind}); }}");
    }
}
