using System.Linq;
using System.Collections.Generic;
using System.Text;
using XSlang;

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
            static const uint SPINE_A_KEY = {{AKey}}u, SPINE_A_COL = {{AKey}}u + SPINE_KEY_WORDS, SPINE_A_NOTE = SPINE_A_COL + 32u * (SPINE_KEY_WORDS - 1u);
            // The key's last word: the number of the prefab the archetype's entities were made from. A command that sets it has a kind of its own.
            static const uint SPINE_KEY_PREFAB = SPINE_KEY_WORDS - 1u, SPINE_PREFAB = {{SpineKinds.PrefabCommand}}u;
            static const uint SPINE_C_ID = {{CId}}u, SPINE_C_OLD = {{COld}}u, SPINE_C_FLAGS = {{CFlags}}u, SPINE_C_TARGET = {{CTarget}}u;
            static const uint SPINE_C_SLOT = {{CSlot}}u, SPINE_C_ROW = {{CRow}}u, SPINE_C_KEY = {{CKey}}u;
            static const uint SPINE_OP_CREATE = {{OpCreate}}u, SPINE_OP_DELETE = {{OpDelete}}u, SPINE_OP_ADD = {{OpAdd}}u, SPINE_OP_REMOVE = {{OpRemove}}u;
            static const uint SPINE_OP_REL_ADD = {{OpRelAdd}}u, SPINE_OP_REL_REMOVE = {{OpRelRemove}}u;
            static const uint SPINE_F_CREATE = {{FCreate}}u, SPINE_F_DELETE = {{FDelete}}u, SPINE_F_MOVES = {{FMoves}}u, SPINE_F_ALIVE = {{FAlive}}u;
            static const uint SPINE_PB_START = {{SpinePlaybackCodegen.StartStage}}u, SPINE_PB_STRIP = {{SpinePlaybackCodegen.StripStage}}u;
            static const uint SPINE_PB_CREATE = {{SpinePlaybackCodegen.CreateStage}}u, SPINE_PB_ROOM = {{SpinePlaybackCodegen.RoomStage}}u, SPINE_PB_AGAIN = {{SpineWorldLayout.AgainStage}}u;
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
            /// A playback's lists of changed entities: a record each, then the misses and the tree's deletes, a word each, then two lists in order (SpinePlaybackOrder).
            uint* _spineChange(uint c) { {{SpineAbi.SlotAddr(SpinePlan.ChangesSlot)}} return (uint*)_a + c * SPINE_CHANGE_WORDS; }
            uint* _spineMisses() { return _spineChange(SPINE_CHANGES); }
            uint* _spineTreeDeletes() { return _spineMisses() + SPINE_CHANGES; }
            uint2* _spineArrivals() { return (uint2*)(_spineTreeDeletes() + SPINE_CHANGES); }
            uint2* _spineLeavers() { return _spineArrivals() + SPINE_CHANGES; }
            uint* _spineTouchedTargets() { return (uint*)(_spineWorldBase() + SPINE_AT_TOUCHED_TARGETS); }
            uint* _spineFreeBlocks(uint cls) { return (uint*)(_spineWorldBase() + SPINE_AT_FREE_BLOCKS) + cls * (SPINE_FREE_PER_CLASS + 1u); }
            uint* _spineQuery(uint q) { return (uint*)(_spineWorldBase() + SPINE_AT_QUERIES) + q * SPINE_QUERY_WORDS; }
            uint64_t _spineValuesAt() { {{SpineAbi.SlotAddr(SpinePlan.ValuesSlot)}} return _a; }
            uint64_t _spinePoolAt() { return _spineWorldBase() + SPINE_AT_POOL; }

            /// Raises a cap's error word (SpineWorldCap) to at least what was asked for; the CPU reads it back and throws.
            void _spineFail(uint cap, uint requested) { uint was; InterlockedMax(_spineWorld()->errors[cap], requested, was); }
            /// A playback has no room for what it is about to do: it is kept, to go on from `stage`, and the world stands still
            /// until the CPU has made the room. A step that has done nothing yet holds it the same, to run then (SPINE_PB_AGAIN).
            void _spineHold(uint stage, uint cap, uint requested)
            {
                SpineWorldMeta* w = _spineWorld();
                _spineFail(cap, requested);
                if (w->playbackPending == 0u) { w->playbackStep = _spineStep; w->playbackRound = _spineRound; w->playbackPhase = _spineFrame.phase; w->heldFrame = _spineFrame.frame; }
                w->playbackPending = stage;
                w->held = 1u;
            }
            bool _spineHeld() { return _spineWorld()->held != 0u; }
            """);
        sb.Append(SpineEntityCode.Reads()).Append(SpineRowNotes.Runtime).Append(layout.Notes.Entities ? SpineRowNotes.Whole : "").Append(SpineEntityCode.Records());
        sb.AppendLine(SpineTree.Header());
        sb.AppendLine("Entity entityOf(uint id) { return _spineEntityOf(id); }");
        sb.AppendLine("/// One past the highest entity id there has been: the rows of a table by entity id.");
        sb.AppendLine("uint entityIds() { return min(_spineWorld()->sequenceId, SPINE_ENTITIES); }");
        sb.AppendLine("/// Which of its system's threads this is: 0 up to one less than the entities, events, relations or numbers it runs for.");
        sb.AppendLine("static uint threadIndex;");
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
        string row = $"{kind}, _spineStride_{n}";
        sb.AppendLine($"{n}* _spineAt_{n}(uint id) {{ return ({n}*)(_spinePoolAt() + _spineRowOf(id, {row})); }}");
        sb.AppendLine($"{n}* _spineAt_{n}(Entity e) {{ return ({n}*)(_spinePoolAt() + _spineRowOf(e, {row})); }}");
        sb.AppendLine($"{n}* _spineAt_{n}(SpinePlace p) {{ return ({n}*)(_spinePoolAt() + _spineRowOf(p, {row})); }}");
        sb.AppendLine($"{n} _spineOf_{n}(uint64_t row) {{ if (row == 0ull) return ({n})0; return *({n}*)(_spinePoolAt() + row); }}");
        sb.AppendLine($"{n} _spineGet_{n}(uint id) {{ return _spineOf_{n}(_spineRowOf(id, {row})); }}");
        sb.AppendLine($"{n} _spineGet_{n}(Entity e) {{ return _spineOf_{n}(_spineRowOf(e, {row})); }}");
        sb.AppendLine($"{n} _spineGet_{n}(SpinePlace p) {{ return _spineOf_{n}(_spineRowOf(p, {row})); }}");
        sb.Append(SpineRowNotes.Component(c, indexed is not null));
        string wrote = c.Watched ? $"if (_spineDiffer_{n}(*({n}*)(_spinePoolAt() + row), v)) _spineWrote_{n}(_spinePlaceOf(id)); " : "";
        if (indexed is null)
        {
            sb.AppendLine($$"""
                void _spineSet_{{n}}(uint id, {{n}} v)
                {
                    uint64_t row = _spineRowOf(id, {{row}});
                    if (row != 0ull) { {{wrote}}*({{n}}*)(_spinePoolAt() + row) = v; return; }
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
                    uint64_t row = _spineRowOf(id, {{row}});
                    if (row != 0ull)
                    {
                        {{n}}* p = ({{n}}*)(_spinePoolAt() + row);
                        if ({{compare}}) _spineIndexMark_{{indexed.Name}}();
                        {{wrote}}*p = v;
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
        string worn = links ? $"if (row == 0ull) row = _spineRowWorn(e.id, {row}); " : "";
        sb.AppendLine($"{n} _spineRead_{n}(Entity e) {{ if (!_spineLive(e)) return ({n})0; uint64_t row = _spineRowOf(e.id, {row}); {worn}return _spineOf_{n}(row); }}");
        // The same for a pixel, where it is: its entity's own by its home, else its material's or its theme's.
        sb.AppendLine($"{n}* _spineSeen_{n}(Entity e, uint4 home) {{ uint64_t own = _spineHomed(home, {row}); if (own != 0ull) return ({n}*)own; "
            + (links ? $"return ({n}*)(_spinePoolAt() + _spineRowWorn(e.id, {row})); }}" : $"return ({n}*)_spinePoolAt(); }}"));
    }

    /// <summary>A tag's or a prefab's <c>has</c> (in its unit's module), its kind or mark a link constant.</summary>
    public static void Tag(StringBuilder sb, string n) => AppendHas(sb, n, $"_spineTagBit_{n}");

    /// <summary>
    /// The tables over every component kind, and what reads them by a kind only known when the frame runs: an index's mark
    /// and the CPU's writes.
    /// </summary>
    public static string Tables(SpineSlots slots, SpineTables tables)
    {
        tables.Add("Strides", slots.Components.Select(c => $"_spineStride_{c.Name}"));
        tables.Number("_spineComponentKinds", slots.Components.Count);
        tables.AddDefaults(slots.Components);
        // Each index over a component, and where its dirty mark is; each link component, and where its link is in it.
        List<SpineIndexSlot> indexes = [.. slots.Indexes.Where(i => i.ComponentKind >= 0)];
        tables.Add("IndexKinds", indexes.SelectMany(i => new[] { $"{i.ComponentKind}u", $"{i.MetaBdaSlot}u" }), 2);
        tables.Number("_spineIndexKindCount", indexes.Count);
        List<SpineComponentSlot> links = [.. slots.Components.Where(c => c.Index == ComponentIndexKind.Link && c.IndexField is not null)];
        tables.Add("LinkKinds", links.SelectMany(c => new[] { $"{c.Kind}u", SpineTables.FieldAt(c.Name, c.IndexField!) }), 2);
        tables.Number("_spineLinkKindCount", links.Count);
        return $$"""
            void _spineIndexMarkAt(uint slot) { {{SpineAbi.SlotAt("slot")}} ((uint*)_a)[2] = 1u; }
            void _spineIndexMarkKind(uint kind)
            {
                for (uint k = 0u; k < _spineIndexKindCount; k++)
                    if (_spineIndexKinds()[k].x == kind) _spineIndexMarkAt(_spineIndexKinds()[k].y);
            }

            """ + CpuWrite;
    }

    /// <summary>
    /// One record of the CPU's (<see cref="SpineCpuComponents"/>): a component's words written as <c>_spineSet</c> writes
    /// a value (in place when the entity has it, else recorded), a tag or a prefab added, or a kind removed. A value's words follow
    /// a mask of which ones the CPU set: the rest keep what the row holds, or the component's defaults for a new one.
    /// </summary>
    private const string CpuWrite = """
            void _spineCpuWrite(uint id, uint kind, uint op, uint* words, uint count)
            {
                if (op == SPINE_OP_REMOVE) { _spineIndexMarkKind(kind); _spineRemove(id, kind); return; }
                if (kind >= _spineComponentKinds) { _spineAddTag(id, kind); return; }
                uint stride = _spineStrides()[kind];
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
                if (changed) { _spineIndexMarkKind(kind); _spineWroteKind(id, kind); }
                if (o != SPINE_NONE) _spineRecord(id, SPINE_OP_ADD, kind, o);
            }

            """;

    private static void AppendHas(StringBuilder sb, string name, string kind)
    {
        sb.AppendLine($"bool _spineHas_{name}(uint id) {{ return _spineHasKind(id, {kind}); }}");
        sb.AppendLine($"bool _spineHas_{name}(Entity e) {{ return _spineHasKind(e, {kind}); }}");
        sb.AppendLine($"bool _spineHas_{name}(SpinePlace p) {{ return _spineHasKind(p, {kind}); }}");
    }
}
