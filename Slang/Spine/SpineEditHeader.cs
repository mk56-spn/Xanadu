using System.Text;
using Xanadu.Core.Storage;
using static Xanadu.Slang.Spine.SpineEdits;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The edit step's own helpers (<see cref="SpineEdits"/>, put before its entry only, not in the shared header): the journal's words, the step that takes a row a round, the
/// checks a new edit passes, and the edits of one entity (spawn, tags, components, a field set or moved, reparenting),
/// each carried out, undone and redone on thread 0. Subtrees (delete, duplicate) are <see cref="SpineEditSubtree"/>'s.
/// Empty for a plan without the edit step.
/// </summary>
internal static class SpineEditHeader
{
    public static string Emit(SpineSlots slots, SpineTables tables)
    {
        if (slots.Edit is not { } code)
            return "";
        const string mark = "_spineIndexMarkKind(kind);";
        tables.Number("ED_LAYOUT", code.Layout);
        var sb = new StringBuilder(32768);
        sb.AppendLine($$"""
            // ── World edits and their undo journal (SpineEdits): a row a round, played back after each ──
            static const uint ED_THREADS = {{Threads}}u, ED_ROW_WORDS = {{RowWords}}u, ED_MOST = {{Most}}u, ED_ENTRY_WORDS = {{EntryWords}}u;
            static const uint ED_ARENA = {{ArenaWords}}u, ED_ROW_AT = {{RowAt}}u, ED_ENTRIES_AT = {{EntriesAt}}u, ED_ARENA_AT = {{ArenaAt}}u;
            static const uint ED_H_LAYOUT = {{HLayout}}u, ED_H_BASE = {{HBase}}u, ED_H_COUNT = {{HCount}}u, ED_H_CURSOR = {{HCursor}}u;
            static const uint ED_H_HEAD = {{HHead}}u, ED_H_TAIL = {{HTail}}u, ED_H_DROPPED = {{HDropped}}u, ED_H_CLEARED = {{HCleared}}u;
            static const uint ED_H_EDITS = {{HEdits}}u, ED_H_LAST = {{HLast}}u, ED_H_STATUS = {{HStatus}}u, ED_H_MODE = {{HMode}}u;
            static const uint ED_H_N = {{HN}}u, ED_H_PAY = {{HPay}}u, ED_H_WORDS = {{HWords}}u, ED_H_OP = {{HOp}}u;
            static const uint ED_H_CMDS = {{HCmds}}u, ED_H_BYTES = {{HBytes}}u, ED_H_ITEMS = {{HItems}}u;
            static const uint ED_R_OP = {{ROp}}u, ED_R_ENTITY = {{REntity}}u, ED_R_TARGET = {{RTarget}}u, ED_R_KIND = {{RKind}}u;
            static const uint ED_R_FIELD = {{RField}}u, ED_R_COUNT = {{RCount}}u, ED_R_INDEX = {{RIndex}}u, ED_R_GROUP = {{RGroup}}u;
            static const uint ED_R_VALUE = {{RValue}}u, ED_R_NEWID = {{RNewId}}u, ED_R_NEWREV = {{RNewRev}}u;
            static const uint ED_R_NUMBER = {{RNumber}}u, ED_R_SHAPE = {{RShape}}u, ED_R_BEFORE = {{RBefore}}u, ED_R_TICKET = {{RTicket}}u, ED_R_ENTRY = {{REntry}}u;
            static const uint ED_E_PAY = {{RowWords}}u, ED_E_WORDS = {{RowWords + 1}}u, ED_H_TICKET = {{HTicket}}u, ED_H_MISSED = {{HMissed}}u, ED_R_MUST = {{RMust}}u, ED_LAST = 0x{{SpineEdit.Last:X8}}u;
            static const uint ED_OP_SPAWN = 1u, ED_OP_DELETE = 2u, ED_OP_DUPLICATE = 3u, ED_OP_ADD_TAG = 4u, ED_OP_REMOVE_TAG = 5u;
            static const uint ED_OP_ADD_COMPONENT = 6u, ED_OP_REMOVE_COMPONENT = 7u, ED_OP_SET = 8u, ED_OP_MOVE = 9u, ED_OP_REPARENT = 10u;
            static const uint ED_OP_UNDO = 11u, ED_OP_REDO = 12u, ED_OP_NUMBER = 13u, ED_OP_FORGET = 14u;
            static const uint ED_S_OK = {{(uint)EditStatus.Ok}}u, ED_S_UNCHANGED = {{(uint)EditStatus.Unchanged}}u, ED_S_DEAD = {{(uint)EditStatus.Dead}}u;
            static const uint ED_S_BADKIND = {{(uint)EditStatus.BadKind}}u, ED_S_BADFIELD = {{(uint)EditStatus.BadField}}u, ED_S_CYCLE = {{(uint)EditStatus.Cycle}}u;
            static const uint ED_S_TOOBIG = {{(uint)EditStatus.TooBig}}u, ED_S_NOTUNDOABLE = {{(uint)EditStatus.NotUndoable}}u;
            static const uint ED_S_NOUNDO = {{(uint)EditStatus.NothingToUndo}}u, ED_S_NOREDO = {{(uint)EditStatus.NothingToRedo}}u;
            static const uint ED_S_UNKNOWN = {{(uint)EditStatus.Unknown}}u, ED_S_CONFLICT = {{(uint)EditStatus.Conflict}}u, ED_S_IDSFULL = {{(uint)EditStatus.IdsFull}}u;
            static const uint ED_M_NONE = 0u, ED_M_ONE = 1u, ED_M_SUBTREE = 2u, ED_M_COALESCE = 3u;
            static const uint ED_MOST_ENTITIES = {{MostEntities}}u, ED_CLAIM = 0x80000000u;

            uint* _spineEdJ() { return _spineList_{{Step}}__journal(); }
            uint* _spineEdMarks() { return _spineList_{{Step}}__marks(); }
            uint* _spineEdOrder() { return _spineList_{{Step}}__order(); }
            uint* _spineEdRow() { return _spineEdJ() + ED_ROW_AT; }
            uint* _spineEdEntry(uint index) { return _spineEdJ() + ED_ENTRIES_AT + (index % ED_MOST) * ED_ENTRY_WORDS; }
            uint _spineEdGet(uint pos) { return _spineEdJ()[ED_ARENA_AT + (pos & (ED_ARENA - 1u))]; }
            void _spineEdPut(uint pos, uint v) { _spineEdJ()[ED_ARENA_AT + (pos & (ED_ARENA - 1u))] = v; }
            /// A prefab's mark: an entity has one prefab, so an edit of it keeps the one before.
            bool _spineEdIsPrefab(uint kind) { return (kind >> 31u) != 0u; }
            bool _spineEdIsTag(uint kind) { return _spineEdIsPrefab(kind) || (kind >= _spineComponentKinds && kind < SPINE_KINDS); }

            // ── The journal (thread 0): a ring of entries over a ring arena, the oldest dropped for room ──
            /// Forgets every entry: an edit too big to keep, or a plan laid out otherwise than the journal's rows.
            void _spineEdClear(uint* j)
            {
                j[ED_H_BASE] += j[ED_H_COUNT];
                j[ED_H_COUNT] = 0u;
                j[ED_H_CURSOR] = 0u;
                j[ED_H_TAIL] = j[ED_H_HEAD];
                j[ED_H_CLEARED] += 1u;
            }
            /// A new edit after an undo: the entries past the cursor can't be redone any more.
            void _spineEdTruncate(uint* j)
            {
                uint cursor = j[ED_H_CURSOR];
                if (cursor >= j[ED_H_COUNT]) return;
                j[ED_H_COUNT] = cursor;
                if (cursor == 0u) { j[ED_H_HEAD] = j[ED_H_TAIL]; return; }
                uint* e = _spineEdEntry(j[ED_H_BASE] + cursor - 1u);
                j[ED_H_HEAD] = e[ED_E_PAY] + e[ED_E_WORDS];
            }
            /// Room for an entry of `words`, the oldest entries dropped until it fits; false, the journal cleared, when it can't.
            bool _spineEdRoom(uint* j, uint words)
            {
                if (words > ED_ARENA) { _spineEdClear(j); return false; }
                while (j[ED_H_COUNT] > 0u && (j[ED_H_COUNT] >= ED_MOST || j[ED_H_HEAD] - j[ED_H_TAIL] + words > ED_ARENA))
                {
                    j[ED_H_BASE] += 1u;
                    j[ED_H_COUNT] -= 1u;
                    if (j[ED_H_CURSOR] > 0u) j[ED_H_CURSOR] -= 1u;
                    j[ED_H_DROPPED] += 1u;
                    j[ED_H_TAIL] = j[ED_H_COUNT] > 0u ? _spineEdEntry(j[ED_H_BASE])[ED_E_PAY] : j[ED_H_HEAD];
                }
                return true;
            }
            /// The row in hand, its payload at `at`, as the newest entry: applied, so the cursor is past it.
            void _spineEdPush(uint* j)
            {
                uint* e = _spineEdEntry(j[ED_H_BASE] + j[ED_H_COUNT]);
                for (uint k = 0u; k < ED_ROW_WORDS; k++) e[k] = j[ED_ROW_AT + k];
                e[ED_E_PAY] = j[ED_H_PAY];
                e[ED_E_WORDS] = j[ED_H_WORDS];
                j[ED_H_COUNT] += 1u;
                j[ED_H_CURSOR] = j[ED_H_COUNT];
                j[ED_H_HEAD] = j[ED_H_PAY] + j[ED_H_WORDS];
            }
            /// The outbox: what the IDE shows of the journal and the last row's outcome.
            void _spineEdReport(uint* j)
            {
                uint* o = _spineOutbox_{{Outbox}}();
                o[0] = j[ED_H_EDITS]; o[1] = j[ED_H_COUNT]; o[2] = j[ED_H_CURSOR]; o[3] = j[ED_H_STATUS];
                o[4] = j[ED_H_LAST]; o[5] = j[ED_H_OP]; o[6] = j[ED_H_DROPPED]; o[7] = j[ED_H_CLEARED];
                o[8] = j[ED_H_BASE]; o[9] = j[ED_H_HEAD] - j[ED_H_TAIL];
                o[10] = j[ED_H_CURSOR] > 0u ? _spineEdEntry(j[ED_H_BASE] + j[ED_H_CURSOR] - 1u)[ED_R_GROUP] : 0u;
                o[11] = j[ED_H_TICKET];
                o[12] = j[ED_H_MISSED];
                for (uint k = 13u; k < 15u; k++) o[k] = 0u;
                o[15] = 1u;
            }
            void _spineEdRefuse(uint* j, uint status) { j[ED_H_STATUS] = status; j[ED_H_MODE] = ED_M_NONE; }

            // ── One entity's edits ──
            /// Words of a component's row, in place when the entity has it, else on a new row of its defaults, added at playback.
            void _spineEdWrite(uint id, uint kind, uint field, uint count, uint* words)
            {
                uint stride = _spineStrides()[kind];
                uint* row;
                uint o = SPINE_NONE;
                if (_spineHasKind(id, kind))
                    row = (uint*)_spineRowAt(id, kind, stride);
                else
                {
                    o = _spineValueAlloc(stride);
                    if (o == SPINE_NONE) return;
                    row = (uint*)(_spineValuesAt() + uint64_t(o));
                    _spineCpuDefault(kind, uint64_t(row));
                }
                for (uint k = 0u; k < count; k++) row[field + k] = words[k];
                {{mark}}
                if (o != SPINE_NONE) _spineRecord(id, SPINE_OP_ADD, kind, o);
            }
            /// A component added with the row kept at arena place `pos` (recorded: the entity lacks it, or is put back now).
            void _spineEdAddFrom(uint id, uint kind, uint pos)
            {
                uint stride = _spineStrides()[kind];
                uint o = _spineValueAlloc(stride);
                if (o == SPINE_NONE) return;
                uint* row = (uint*)(_spineValuesAt() + uint64_t(o));
                for (uint w = 0u; w < stride / 4u; w++) row[w] = _spineEdGet(pos + w);
                {{mark}}
                _spineRecord(id, SPINE_OP_ADD, kind, o);
            }
            void _spineEdRemoveKind(uint id, uint kind) { {{mark}} _spineRemove(id, kind); }
            /// Whether `id` is `top` or under it.
            bool _spineEdUnder(uint id, uint top)
            {
                for (uint depth = 0u; id < SPINE_ENTITIES && depth <= SPINE_TREE_DEPTH; depth++)
                {
                    if (id == top) return true;
                    id = _spineTreeRows()[id].parent;
                }
                return false;
            }
            /// A child moved under `parent` at `index` (SPINE_NONE: after the last), or out of the tree (`parent` SPINE_NONE).
            void _spineEdPlace(uint id, uint parent, uint index)
            {
                uint was = _spineTreeRows()[id].parent;
                if (parent == SPINE_NONE) { if (was != SPINE_NONE) _spineTreeOrphan(id, was); return; }
                if (index == SPINE_NONE) index = childCount(parent) - (was == parent ? 1u : 0u);
                _spineTreeInsert(id, parent, index);
            }
            """);
        SpineEditScene.Emit(sb, code, tables);
        EmitCheck(sb);
        EmitOne(sb, mark);
        SpineEditSubtree.Emit(sb, code, tables);
        SpineEditStep.Emit(sb);
        return sb.ToString();
    }

    /// <summary>A new row's checks (thread 0): its status, its mode, the payload words it keeps, and a subtree walked.</summary>
    private static void EmitCheck(StringBuilder sb) => sb.AppendLine("""
        /// Whether the newest entry is a set of the same field in the same drag (its group), which this row joins.
        bool _spineEdJoins(uint* j, uint* row)
        {
            uint count = j[ED_H_COUNT];
            if (row[ED_R_GROUP] == 0u || count == 0u || j[ED_H_CURSOR] != count) return false;
            uint* e = _spineEdEntry(j[ED_H_BASE] + count - 1u);
            return (e[ED_R_OP] == ED_OP_SET || e[ED_R_OP] == ED_OP_MOVE) && e[ED_R_OP] == row[ED_R_OP] && e[ED_R_GROUP] == row[ED_R_GROUP]
                && e[ED_R_ENTITY] == row[ED_R_ENTITY] && e[ED_R_KIND] == row[ED_R_KIND] && e[ED_R_FIELD] == row[ED_R_FIELD]
                && e[ED_R_COUNT] == row[ED_R_COUNT];
        }
        void _spineEdCheck(uint* j)
        {
            uint* row = _spineEdRow();
            uint op = row[ED_R_OP], id = row[ED_R_ENTITY], kind = row[ED_R_KIND], target = row[ED_R_TARGET];
            j[ED_H_MODE] = ED_M_ONE;
            j[ED_H_STATUS] = ED_S_OK;
            j[ED_H_WORDS] = 0u;
            j[ED_H_N] = 0u;
            if (op == ED_OP_FORGET) { _spineEdClear(j); j[ED_H_MODE] = ED_M_NONE; return; }
            if (op == 0u || op > ED_OP_REPARENT && op != ED_OP_NUMBER) { _spineEdRefuse(j, ED_S_UNKNOWN); return; }
            if (op == ED_OP_SPAWN)
            {
                if (target != SPINE_NONE && !_spineAlive(target)) { _spineEdRefuse(j, ED_S_DEAD); return; }
                uint top = min(_spineWorld()->freeTop, SPINE_ENTITIES);
                if (top == 0u && _spineWorld()->sequenceId >= SPINE_ENTITIES) { _spineEdRefuse(j, ED_S_IDSFULL); return; }
            }
            else if (!_spineAlive(id)) { _spineEdRefuse(j, ED_S_DEAD); return; }
            if (op == ED_OP_NUMBER) { _spineEdNumber(j, row); return; }
            if (op == ED_OP_SPAWN || op == ED_OP_REPARENT) _spineEdBefore(row);
            bool component = kind < _spineComponentKinds;
            if (op == ED_OP_ADD_TAG || op == ED_OP_REMOVE_TAG)
            {
                if (!_spineEdIsTag(kind)) { _spineEdRefuse(j, ED_S_BADKIND); return; }
                if (_spineHasKind(id, kind) == (op == ED_OP_ADD_TAG)) { _spineEdRefuse(j, ED_S_UNCHANGED); return; }
                if (_spineEdIsPrefab(kind)) j[ED_H_WORDS] = 1u;
            }
            if (op == ED_OP_ADD_COMPONENT || op == ED_OP_REMOVE_COMPONENT)
            {
                if (!component) { _spineEdRefuse(j, ED_S_BADKIND); return; }
                if (_spineHasKind(id, kind) == (op == ED_OP_ADD_COMPONENT)) { _spineEdRefuse(j, ED_S_UNCHANGED); return; }
                if (op == ED_OP_REMOVE_COMPONENT) j[ED_H_WORDS] = _spineStrides()[kind] / 4u;
            }
            if (op == ED_OP_SET || op == ED_OP_MOVE)
            {
                if (!component) { _spineEdRefuse(j, ED_S_BADKIND); return; }
                uint count = row[ED_R_COUNT];
                if (count == 0u || count > 4u || row[ED_R_FIELD] + count > _spineStrides()[kind] / 4u) { _spineEdRefuse(j, ED_S_BADFIELD); return; }
                j[ED_H_WORDS] = 1u + count;
            }
            if (op == ED_OP_REPARENT)
            {
                SpineTreeRow tr = _spineTreeRows()[id];
                if (target != SPINE_NONE && !_spineAlive(target)) { _spineEdRefuse(j, ED_S_DEAD); return; }
                if (target != SPINE_NONE && _spineEdUnder(target, id)) { _spineEdRefuse(j, ED_S_CYCLE); return; }
                if (target == tr.parent && (target == SPINE_NONE || row[ED_R_INDEX] == SPINE_NONE || row[ED_R_INDEX] == tr.index))
                {
                    _spineEdRefuse(j, ED_S_UNCHANGED);
                    return;
                }
                j[ED_H_WORDS] = 2u;
            }
            bool joins = _spineEdJoins(j, row);
            _spineEdTruncate(j);
            if (joins) { j[ED_H_MODE] = ED_M_COALESCE; return; }
            if (op == ED_OP_DELETE || op == ED_OP_DUPLICATE) _spineEdWalkInto(j, id);
        }
        """);

    /// <summary>One entity's edits on thread 0: what they replace kept, carried out (again, for a redo) and undone.</summary>
    private static void EmitOne(StringBuilder sb, string mark) => sb.AppendLine("""
        /// What a one-entity edit replaces, kept at `pay`.
        void _spineEdKeepOne(uint* row, uint pay)
        {
            uint op = row[ED_R_OP], id = row[ED_R_ENTITY], kind = row[ED_R_KIND];
            if (_spineEdIsPrefab(kind) && (op == ED_OP_ADD_TAG || op == ED_OP_REMOVE_TAG))
                _spineEdPut(pay, _spineArch(_spineNodes()[id].arch)[SPINE_A_KEY + SPINE_KEY_PREFAB]);
            if (op == ED_OP_REMOVE_COMPONENT)
            {
                uint* src = (uint*)_spineRowAt(id, kind, _spineStrides()[kind]);
                for (uint w = 0u; w < _spineStrides()[kind] / 4u; w++) _spineEdPut(pay + w, src[w]);
            }
            if (op == ED_OP_SET || op == ED_OP_MOVE)
            {
                bool had = _spineHasKind(id, kind);
                _spineEdPut(pay, had ? 1u : 0u);
                uint* src = (uint*)_spineRowAt(id, kind, _spineStrides()[kind]);
                for (uint k = 0u; k < row[ED_R_COUNT]; k++) _spineEdPut(pay + 1u + k, had ? src[row[ED_R_FIELD] + k] : 0u);
            }
            if (op == ED_OP_REPARENT)
            {
                SpineTreeRow tr = _spineTreeRows()[id];
                _spineEdPut(pay, tr.parent);
                _spineEdPut(pay + 1u, tr.index);
            }
        }
        /// Claims dead id `id` at revision `rev`, for a redo of a spawn to make again; false when it is alive.
        bool _spineEdClaimOne(uint id, uint rev)
        {
            if (id >= SPINE_ENTITIES || _spineAlive(id)) return false;
            _spineEdMarks()[id] |= ED_CLAIM;
            _spineEdTakeClaimed(id);
            _spineEdMarks()[id] &= ~ED_CLAIM;
            _spineNodes()[id].rev = rev;
            return true;
        }
        /// Carries a one-entity edit out: fresh, or again with the id it had (a redo).
        void _spineEdDoOne(uint* j, uint* row, bool again)
        {
            uint op = row[ED_R_OP], id = row[ED_R_ENTITY], kind = row[ED_R_KIND];
            if (op == ED_OP_SPAWN)
            {
                if (again && !_spineEdClaimOne(row[ED_R_NEWID], row[ED_R_NEWREV])) { _spineEdRefuse(j, ED_S_CONFLICT); return; }
                Entity e = _spineEdMake(row, again);
                if (e.id >= SPINE_ENTITIES) { _spineEdRefuse(j, row[ED_R_ENTRY] == SPINE_NONE ? ED_S_IDSFULL : ED_S_BADKIND); return; }
                row[ED_R_NEWID] = e.id;
                row[ED_R_NEWREV] = e.gen;
                id = e.id;
                uint parent = row[ED_R_TARGET];
                if (parent != SPINE_NONE && _spineAlive(parent))
                {
                    if (row[ED_R_INDEX] == SPINE_NONE) _spineTreeAdopt(id, parent);
                    else _spineTreeInsert(id, parent, row[ED_R_INDEX]);
                }
                j[ED_H_LAST] = id;
                return;
            }
            if (again && !_spineAlive(id)) { _spineEdRefuse(j, ED_S_DEAD); return; }
            if (op == ED_OP_ADD_TAG) _spineAddTag(id, kind);
            else if (op == ED_OP_REMOVE_TAG) _spineRemove(id, kind);
            else if (op == ED_OP_ADD_COMPONENT)
            {
                uint o = _spineValueAlloc(_spineStrides()[kind]);
                if (o == SPINE_NONE) return;
                _spineCpuDefault(kind, _spineValuesAt() + uint64_t(o));
                {{MARK}}
                _spineRecord(id, SPINE_OP_ADD, kind, o);
            }
            else if (op == ED_OP_REMOVE_COMPONENT) _spineEdRemoveKind(id, kind);
            else if (op == ED_OP_SET || op == ED_OP_MOVE) _spineEdWrite(id, kind, row[ED_R_FIELD], row[ED_R_COUNT], row + ED_R_VALUE);
            else if (op == ED_OP_REPARENT)
            {
                if (row[ED_R_TARGET] != SPINE_NONE && (!_spineAlive(row[ED_R_TARGET]) || _spineEdUnder(row[ED_R_TARGET], id))) { _spineEdRefuse(j, ED_S_CYCLE); return; }
                _spineEdPlace(id, row[ED_R_TARGET], row[ED_R_INDEX]);
            }
        }
        /// Puts back what a one-entity edit replaced (kept at `pay`).
        void _spineEdUndoOne(uint* j, uint* row, uint pay)
        {
            uint op = row[ED_R_OP], id = row[ED_R_ENTITY], kind = row[ED_R_KIND];
            if (op == ED_OP_SPAWN)
            {
                uint made = row[ED_R_NEWID];
                if (made < SPINE_ENTITIES && _spineAlive(made) && _spineNodes()[made].rev == row[ED_R_NEWREV])
                    _spineRecord(made, SPINE_OP_DELETE, 0u, SPINE_NONE);
                return;
            }
            if (!_spineAlive(id)) { _spineEdRefuse(j, ED_S_DEAD); return; }
            if ((op == ED_OP_ADD_TAG || op == ED_OP_REMOVE_TAG) && _spineEdIsPrefab(kind)) _spineSetPrefab(id, _spineEdGet(pay));
            else if (op == ED_OP_ADD_TAG) _spineRemove(id, kind);
            else if (op == ED_OP_REMOVE_TAG) _spineAddTag(id, kind);
            else if (op == ED_OP_ADD_COMPONENT) _spineEdRemoveKind(id, kind);
            else if (op == ED_OP_REMOVE_COMPONENT) _spineEdAddFrom(id, kind, pay);
            else if (op == ED_OP_SET || op == ED_OP_MOVE)
            {
                if (_spineEdGet(pay) == 0u) { _spineEdRemoveKind(id, kind); return; }
                uint old[4];
                for (uint k = 0u; k < 4u; k++) old[k] = k < row[ED_R_COUNT] ? _spineEdGet(pay + 1u + k) : 0u;
                if (!_spineHasKind(id, kind)) { _spineEdRefuse(j, ED_S_BADKIND); return; }
                uint* dst = (uint*)_spineRowAt(id, kind, _spineStrides()[kind]);
                for (uint k = 0u; k < row[ED_R_COUNT]; k++) dst[row[ED_R_FIELD] + k] = old[k];
                _spineWroteKind(id, kind);
                {{MARK}}
            }
            else if (op == ED_OP_REPARENT)
            {
                uint parent = _spineEdGet(pay), index = _spineEdGet(pay + 1u);
                if (parent != SPINE_NONE && !_spineAlive(parent)) { _spineEdRefuse(j, ED_S_DEAD); return; }
                _spineEdPlace(id, parent, index);
            }
        }
        /// Joins a drag's set to the newest entry, which keeps what the drag's first set replaced.
        void _spineEdJoin(uint* j)
        {
            uint* row = _spineEdRow();
            uint* e = _spineEdEntry(j[ED_H_BASE] + j[ED_H_COUNT] - 1u);
            for (uint k = 0u; k < 4u; k++) e[ED_R_VALUE + k] = row[ED_R_VALUE + k];
            _spineEdWrite(row[ED_R_ENTITY], row[ED_R_KIND], row[ED_R_FIELD], row[ED_R_COUNT], row + ED_R_VALUE);
        }
        """.Replace("{{MARK}}", mark));
}
