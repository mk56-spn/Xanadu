namespace Xanadu.Slang.Spine;

/// <summary>
/// The entity tree's part of playback (Docs/xslang/spine.md §9.4e), in two halves: planning (<see cref="Functions"/>'s
/// plan phase, before anything moves) gathers entries and sorts them, so the pool reserve can size the blocks the tree
/// will need; applying (after the rows settle) moves each parent's children and rewrites the rows.
/// <list type="number">
/// <item>Each child's last tree command wins (its own key in the fold, beside the components'), as an add or remove does.
/// Its fold slot is written onto the command when the tree finishes, so the clear phase frees it.</item>
/// <item>A deleted entity leaves its parent's children, and its own children are left without a parent (Friflo's
/// <c>DeleteNode</c>): they keep their own subtrees.</item>
/// <item>Each winning command becomes entries: a leave from the parent the child had (keyed by its index there) and an
/// arrival at its new parent: an insert keyed by the index asked for, an add after every other. No row changes while
/// planning: leaves and removals are deferred to the apply's end, so a pool shortage drops the playback cleanly.</item>
/// <item>The entries are sorted (bitonic, one workgroup) by parent, then leaves, inserts and adds, then index, then the
/// order the commands were recorded in. Each parent's run of entries is one thread's: children inserted take the
/// indexes they asked for (several asking the same one go in recorded order, pushed along), added ones go last, and the
/// children kept fill the places left, in the order they had. With one change a playback to a parent, that is exactly
/// Friflo's <c>InsertChild</c> / <c>AddChild</c> / <c>RemoveChild</c>.</item>
/// <item>A parent's run of children moves to a new block of the pool when it changes in the middle or outgrows its
/// block; adds that fit are written in place. The kept children of a moved run are copied by every thread together.</item>
/// <item>Every child given a parent walks up from it: reaching itself is a cycle, not reaching the top in
/// <see cref="SpineWorldLayout.TreeDepth"/> steps is too deep; both raise <see cref="SpineWorldCap.Tree"/>.</item>
/// </list>
/// A command aimed at a child or parent that is not alive after the playback raises the dead-target word, as an add does.
/// </summary>
internal static class SpineTreePlayback
{
    /// <summary>The tree's helpers and phases, each a function of its item (or of the thread), for the playback source.</summary>
    public static string Functions() => $$"""
        uint _spineTreeFoldKey(uint id) { return ((id << 8u) + 1u) | 0x80000000u; }
        uint _spinePbTreeWork() { return _spineTreeMeta()[SPINE_TM_COMMANDS] + _spineTreeMeta()[SPINE_TM_DELETES]; }
        uint _spinePbTreeDeletes() { return min(_spineTreeMeta()[SPINE_TM_DELETES], SPINE_CHANGES); }
        uint _spinePbTreeEntryCount() { return min(_spineTreeMeta()[SPINE_TM_ENTRIES], SPINE_TREE_ENTRIES); }
        uint _spinePbTreeRewriteCount() { return min(_spineTreeMeta()[SPINE_TM_REWRITES], SPINE_TREE_ENTRIES); }
        bool _spinePbDeletedNow(uint id)
        {
            uint c = id < SPINE_ENTITIES ? _spineChangeOf()[id] : SPINE_NONE;
            return c < SPINE_CHANGES && (_spineChange(c)[SPINE_C_FLAGS] & SPINE_F_DELETE) != 0u;
        }
        /// Whether an entity is alive once this playback's moves settle: created now, or alive and not deleted now.
        bool _spinePbWillAlive(uint id)
        {
            if (id >= SPINE_ENTITIES) return false;
            uint c = _spineChangeOf()[id];
            if (c < SPINE_CHANGES)
            {
                uint f = _spineChange(c)[SPINE_C_FLAGS];
                if ((f & SPINE_F_DELETE) != 0u) return false;
                // F_MOVES: a dead CPU entity's add/remove makes it alive in the move phase (a dead GPU id's was refused).
                if ((f & (SPINE_F_ALIVE | SPINE_F_CREATE | SPINE_F_MOVES)) != 0u) return true;
            }
            return _spineAlive(id);
        }

        /// A tree command claims its child's tree slot in the fold; the last one recorded wins.
        void _spinePbTreeClaim(uint4 cmd)
        {
            uint slot = _spineFoldKeySlot(_spineTreeFoldKey(cmd.x), true);
            if (slot == SPINE_NONE) { _spineFail(SPINE_ERR_COMMANDS, SPINE_FOLD + 1u); return; }
            uint64_t prior;
            InterlockedMax(_spineFold()[slot].seq, _spineCmdSeq(cmd) + 1ull, prior);
            uint was;
            InterlockedAdd(_spineTreeMeta()[SPINE_TM_COMMANDS], 1u, was);
        }
        /// A deleted entity that was in the tree, for the tree's phases (scanned before any row changes).
        void _spinePbTreeDeleteScan(uint i)
        {
            if (i >= _spinePbChanges()) return;
            uint* r = _spineChange(i);
            uint flags = r[SPINE_C_FLAGS], id = r[SPINE_C_ID];
            if ((flags & SPINE_F_DELETE) == 0u || (flags & SPINE_F_ALIVE) == 0u) return;
            SpineTreeRow row = _spineTreeRows()[id];
            if (row.parent == SPINE_NONE && row.count == 0u) return;
            uint d;
            InterlockedAdd(_spineTreeMeta()[SPINE_TM_DELETES], 1u, d);
            if (d < SPINE_CHANGES) _spineTreeDeletes()[d] = id;
        }
        /// An entry: group 0 a leave (key: the index it had), 1 an insert (key: the index asked), 2 an add.
        void _spinePbTreeEntry(uint parent, uint group, uint key, uint command)
        {
            uint at;
            InterlockedAdd(_spineTreeMeta()[SPINE_TM_ENTRIES], 1u, at);
            if (at < SPINE_TREE_ENTRIES) _spineTreeEntries()[at] = uint4(parent, (group << 24u) | min(key, 0xFFFFFFu), command, 0u);
        }

        // A deleted member leaves its parent (its row is cleared when the tree applies).
        void _spine_pb_tree_leave_at(uint i)
        {
            if (i >= _spinePbTreeDeletes()) return;
            uint d = _spineTreeDeletes()[i];
            SpineTreeRow r = _spineTreeRows()[d];
            if (r.parent != SPINE_NONE) _spinePbTreeEntry(r.parent, 0u, r.index, SPINE_NONE);
        }

        // Each winning tree command: its leave and its arrival. A remove takes the child out at the apply's end.
        void _spine_pb_tree_gather_at(uint i)
        {
            if (i >= _spinePbCommands()) return;
            uint4 cmd = _spineCommands()[i];
            uint c = cmd.x, op = cmd.y & 255u;
            if (op < SPINE_OP_ADOPT || c >= SPINE_ENTITIES) return;
            uint slot = _spineFoldKeySlot(_spineTreeFoldKey(c), false);
            if (slot == SPINE_NONE || _spineFold()[slot].seq != _spineCmdSeq(cmd) + 1ull) return;
            uint p = cmd.w, at = 0u;
            if (op == SPINE_OP_INSERT) { uint* v = (uint*)(_spineValuesAt() + uint64_t(cmd.w)); p = v[0]; at = v[1]; }
            if (!_spinePbWillAlive(c)) { _spinePbDead(c, _spinePbDeletedNow(c)); return; }
            SpineTreeRow r = _spineTreeRows()[c];
            if (op == SPINE_OP_ORPHAN)
            {
                if (r.parent != p) return;
                _spinePbTreeEntry(p, 0u, r.index, i);
                return;
            }
            if (!_spinePbWillAlive(p)) { _spinePbDead(p < SPINE_ENTITIES ? p : SPINE_NONE, _spinePbDeletedNow(p)); return; }
            if (p == c) { _spineFail(SPINE_ERR_TREE, c + 1u); return; }
            if (r.parent == p && (op == SPINE_OP_ADOPT || r.index == at)) return;
            if (r.parent != SPINE_NONE) _spinePbTreeEntry(r.parent, 0u, r.index, SPINE_NONE);
            _spinePbTreeEntry(p, op == SPINE_OP_INSERT ? 1u : 2u, at, i);
        }

        bool _spinePbTreeBefore(uint4 a, uint4 b)
        {
            if (a.x != b.x) return a.x < b.x;
            if (a.y != b.y) return a.y < b.y;
            if (a.z >= SPINE_CMDS || b.z >= SPINE_CMDS) return a.z < b.z;
            return _spineCmdSeq(_spineCommands()[a.z]) < _spineCmdSeq(_spineCommands()[b.z]);
        }
        void _spine_pb_tree_sort(uint t, uint threads)
        {
            uint n = _spinePbTreeEntryCount();
            uint4* buf = _spineTreeEntries();
            uint size = 1u;
            while (size < n) size <<= 1u;
            for (uint i = n + t; i < size; i += threads) buf[i] = uint4(SPINE_NONE, SPINE_NONE, SPINE_NONE, 0u);
            DeviceMemoryBarrierWithGroupSync();
            for (uint k = 2u; k <= size; k <<= 1u)
            {
                for (uint j = k >> 1u; j > 0u; j >>= 1u)
                {
                    for (uint i = t; i < size; i += threads)
                    {
                        uint l = i ^ j;
                        if (l <= i) continue;
                        uint4 x = buf[i], y = buf[l];
                        if (_spinePbTreeBefore(y, x) == ((i & k) == 0u)) { buf[i] = y; buf[l] = x; }
                    }
                    DeviceMemoryBarrierWithGroupSync();
                }
            }
        }

        // A thread a parent's run of entries: its new count and block, and where each arrival goes.
        void _spine_pb_tree_segment_at(uint k)
        {
            uint n = _spinePbTreeEntryCount();
            if (k >= n) return;
            uint4* en = _spineTreeEntries();
            uint p = en[k].x;
            if ((k > 0u && en[k - 1u].x == p) || !_spineAlive(p)) return;
            uint leaves = 0u, inserts = 0u, adds = 0u;
            for (uint e = k; e < n && en[e].x == p; e++)
            {
                uint g = en[e].y >> 24u;
                if (g == 0u) leaves++; else if (g == 1u) inserts++; else adds++;
            }
            SpineTreeRow r = _spineTreeRows()[p];
            uint kept = r.count - min(leaves, r.count), total = kept + inserts + adds, block = r.block;
            if (leaves != 0u || inserts != 0u || block == SPINE_NONE || _spineTreeRoom(r.count) != _spineTreeRoom(total))
            {
                block = total > 0u ? _spineAllocBlock(_spineTreeRoom(total) * 4u) : SPINE_NONE;
                if (total > 0u && block == SPINE_NONE) return;
                // The old block is read by the rewrite and freed after it: never freed in a phase that allocates.
                if (r.block != SPINE_NONE)
                {
                    uint w;
                    InterlockedAdd(_spineTreeMeta()[SPINE_TM_REWRITES], 1u, w);
                    if (w < SPINE_TREE_ENTRIES) _spineTreeRewrites()[w] = uint4(p, r.block, r.count, k);
                }
            }
            uint* to = _spineTreeBlock(block);
            int most = -2147483647;
            for (uint e = 0u; e < inserts; e++)
            {
                uint at = k + leaves + e;
                most = max(most, int(en[at].y & 0xFFFFFFu) - int(e));
                uint g = min(uint(most), kept), c = _spineCommands()[en[at].z].x;
                en[at].w = g;
                to[e + g] = c;
                _spineTreeRows()[c].parent = p;
                _spineTreeRows()[c].index = e + g;
            }
            for (uint a = 0u; a < adds; a++)
            {
                uint c = _spineCommands()[en[k + leaves + inserts + a].z].x, f = kept + inserts + a;
                to[f] = c;
                _spineTreeRows()[c].parent = p;
                _spineTreeRows()[c].index = f;
            }
            _spineTreeRows()[p].count = total;
            _spineTreeRows()[p].block = block;
        }

        /// The first entry from `from` past parent `p`'s entries of groups up to `group`.
        uint _spinePbTreeGroupEnd(uint from, uint p, uint group)
        {
            uint4* en = _spineTreeEntries();
            uint lo = from, hi = _spinePbTreeEntryCount();
            while (lo < hi)
            {
                uint mid = (lo + hi) >> 1u;
                if (en[mid].x == p && (en[mid].y >> 24u) <= group) lo = mid + 1u; else hi = mid;
            }
            return lo;
        }
        // A moved run's kept children into the new block, every thread on each run in turn: a kept child is the r-th
        // kept (r: its old index less the leavers before it), and goes after the inserts placed before it (their g <= r).
        void _spine_pb_tree_rewrite_at(uint lane, uint lanes, uint w)
        {
            uint4 rw = _spineTreeRewrites()[w];
            uint4* en = _spineTreeEntries();
            uint p = rw.x, s = rw.w;
            uint leaves = _spinePbTreeGroupEnd(s, p, 0u) - s;
            if (leaves >= rw.z) return;
            uint inserts = _spinePbTreeGroupEnd(s + leaves, p, 1u) - s - leaves;
            uint* from = _spineTreeBlock(rw.y);
            uint* to = _spineTreeBlock(_spineTreeRows()[p].block);
            for (uint j = lane; j < rw.z; j += lanes)
            {
                uint lo = 0u, hi = leaves;
                while (lo < hi) { uint mid = (lo + hi) >> 1u; if ((en[s + mid].y & 0xFFFFFFu) < j) lo = mid + 1u; else hi = mid; }
                if (lo < leaves && (en[s + lo].y & 0xFFFFFFu) == j) continue;
                uint r = j - lo, a = 0u, b = inserts;
                while (a < b) { uint mid = (a + b) >> 1u; if (en[s + leaves + mid].w <= r) a = mid + 1u; else b = mid; }
                uint c = from[j];
                to[r + a] = c;
                _spineTreeRows()[c].index = r + a;
            }
        }

        // Old blocks back to the pool, deleted members and removed children emptied, every arrival's walk up for a cycle,
        // and each tree command's fold slot kept on the command for the clear.
        void _spine_pb_tree_end_at(uint t, uint threads)
        {
            for (uint w = t; w < _spinePbTreeRewriteCount(); w += threads)
            {
                uint4 rw = _spineTreeRewrites()[w];
                _spineFreeBlock(rw.y, _spineTreeRoom(rw.z) * 4u);
            }
            for (uint i = t; i < _spinePbTreeDeletes(); i += threads)
            {
                uint d = _spineTreeDeletes()[i];
                SpineTreeRow r = _spineTreeRows()[d];
                if (r.block != SPINE_NONE)
                {
                    uint* kids = _spineTreeBlock(r.block);
                    for (uint j = 0u; j < r.count; j++)
                    {
                        uint c = kids[j];
                        if (c < SPINE_ENTITIES && _spineTreeRows()[c].parent == d)
                        {
                            _spineTreeRows()[c].parent = SPINE_NONE;
                            _spineTreeRows()[c].index = 0u;
                        }
                    }
                    _spineFreeBlock(r.block, _spineTreeRoom(r.count) * 4u);
                }
                _spineTreeRows()[d].parent = SPINE_NONE;
                _spineTreeRows()[d].index = 0u;
                _spineTreeRows()[d].count = 0u;
                _spineTreeRows()[d].block = SPINE_NONE;
            }
            uint n = _spinePbTreeEntryCount();
            uint4* en = _spineTreeEntries();
            for (uint e = t; e < n; e += threads)
            {
                uint4 entry = en[e];
                if ((entry.y >> 24u) == 0u && entry.z < SPINE_CMDS)
                {
                    uint c = _spineCommands()[entry.z].x;
                    if (c < SPINE_ENTITIES) { _spineTreeRows()[c].parent = SPINE_NONE; _spineTreeRows()[c].index = 0u; }
                    continue;
                }
                if ((entry.y >> 24u) == 0u || entry.z >= SPINE_CMDS) continue;
                uint ch = _spineCommands()[entry.z].x, x = entry.x, steps = 0u;
                while (x != SPINE_NONE && x != ch && steps < SPINE_TREE_DEPTH) { x = _spineTreeRows()[x].parent; steps++; }
                if (x == ch) _spineFail(SPINE_ERR_TREE, ch + 1u);
                else if (x != SPINE_NONE) _spineFail(SPINE_ERR_TREE, SPINE_TREE_TOO_DEEP | (ch + 1u));
            }
            for (uint i = t; i < _spinePbCommands(); i += threads)
            {
                uint4 cmd = _spineCommands()[i];
                if ((cmd.y & 255u) >= SPINE_OP_ADOPT && cmd.x < SPINE_ENTITIES)
                    _spineCommands()[i].z = _spineFoldKeySlot(_spineTreeFoldKey(cmd.x), false);
            }
        }
        void _spine_pb_tree_reset()
        {
            uint* m = _spineTreeMeta();
            if (m[SPINE_TM_ENTRIES] != 0u || m[SPINE_TM_DELETES] != 0u) m[SPINE_TM_CHANGES] = m[SPINE_TM_CHANGES] + 1u;
            m[SPINE_TM_COMMANDS] = 0u; m[SPINE_TM_ENTRIES] = 0u; m[SPINE_TM_DELETES] = 0u; m[SPINE_TM_REWRITES] = 0u;
        }
        void _spine_pb_tree_drop()
        {
            uint* m = _spineTreeMeta();
            m[SPINE_TM_COMMANDS] = 0u; m[SPINE_TM_ENTRIES] = 0u; m[SPINE_TM_DELETES] = 0u; m[SPINE_TM_REWRITES] = 0u;
        }

        // Planning: before any row changes, gather entries and sort them (the pool reserve reads them).
        void _spine_pb_tree_plan_at(uint t)
        {
            uint changes = _spinePbChanges();
            for (uint i = t; i < changes; i += {{SpinePlan.PlaybackThreads}}u) _spinePbTreeDeleteScan(i);
            DeviceMemoryBarrierWithGroupSync();
            if (_spinePbTreeWork() == 0u) return;
            uint deletes = _spinePbTreeDeletes();
            for (uint i = t; i < deletes; i += {{SpinePlan.PlaybackThreads}}u) _spine_pb_tree_leave_at(i);
            DeviceMemoryBarrierWithGroupSync();
            uint commands = _spinePbCommands();
            for (uint i = t; i < commands; i += {{SpinePlan.PlaybackThreads}}u) _spine_pb_tree_gather_at(i);
            DeviceMemoryBarrierWithGroupSync();
            _spine_pb_tree_sort(t, {{SpinePlan.PlaybackThreads}}u);
            DeviceMemoryBarrierWithGroupSync();
        }

        // Applying: after the rows settled, move children into their blocks; a pool shortage drops the tree cleanly.
        void _spine_pb_tree_apply_at(uint t)
        {
            if (_spinePbTreeWork() == 0u) return;
            if (_spinePoolFailed()) { if (t == 0u) _spine_pb_tree_drop(); return; }
            uint n = _spinePbTreeEntryCount();
            for (uint k = t; k < n; k += {{SpinePlan.PlaybackThreads}}u) _spine_pb_tree_segment_at(k);
            DeviceMemoryBarrierWithGroupSync();
            for (uint w = 0u; w < _spinePbTreeRewriteCount(); w++) _spine_pb_tree_rewrite_at(t, {{SpinePlan.PlaybackThreads}}u, w);
            DeviceMemoryBarrierWithGroupSync();
            _spine_pb_tree_end_at(t, {{SpinePlan.PlaybackThreads}}u);
            DeviceMemoryBarrierWithGroupSync();
            if (t == 0u) _spine_pb_tree_reset();
        }
        """;
}
