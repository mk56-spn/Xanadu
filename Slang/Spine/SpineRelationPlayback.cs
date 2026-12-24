namespace Xanadu.Slang.Spine;

/// <summary>
/// Relations' part of playback (<see cref="SpinePlaybackCodegen"/>, every thread of its one workgroup):
/// Friflo's <c>AddRelation</c>, <c>RemoveRelation</c> and, for a deleted entity, <c>RemoveEntityRelations</c> and a
/// link relation's <c>RemoveLinksWithTarget</c>. Before anything of the playback is applied, one sweep gathers each
/// type's commands and sees whether anything was deleted; a type whose rows and commands together are more than it has
/// room for holds the playback until it has (<see cref="Room"/>). Then, after the values, a type at a time: its commands
/// become records keyed by (owner, key) and are sorted, and its rows, already in that order, are merged in; the first
/// record of each (owner, key) decides, the command recorded last winning over the row (an add's value replaces it, a
/// remove drops it); a dead owner, or a link relation's dead target, drops it too; the survivors are compacted, still in
/// order, and copied back. A type with no commands on a playback that deleted nothing is left alone. A row that
/// appears or disappears (an absent row added, a present row removed; an add replacing a value is no event) raises
/// <c>RelationAdded&lt;R&gt;</c> / <c>RelationRemoved&lt;R&gt;</c> when consumed, ordered by recording step, owner
/// id and key. One code for every type, whose sizes and buffers are data (<see cref="SpineRelationTypes"/>).
/// </summary>
internal static class SpineRelationPlayback
{
    private const int Threads = SpinePlan.PlaybackThreads;

    public static string Source => Sort + Room + Play + """
        void _spineRelationsPlayback(uint t)
        {
            for (uint type = 0u; type < _spineRelationCount; type++) _spineRelPlay(_spineRel(type), t);
        }

        """;

    /// <summary>The sweep of the commands, and the hold when a type hasn't room for its rows and theirs.</summary>
    private static string Room => $$"""
        void _spineRelationsRoom(uint t)
        {
            if (_spineRelationCount == 0u) return;
            for (uint type = 0u; t == 0u && type < _spineRelationCount; type++)
            {
                uint* work = _spineRel(type).works();
                work[{{SpineRelations.CommandsWord}}] = 0u; work[{{SpineRelations.DeletedWord}}] = 0u;
            }
            DeviceMemoryBarrierWithGroupSync();
            uint commands = min(_spineWorld()->cmdCount, SPINE_CMDS);
            bool deleted = false;
            for (uint i = t; i < commands; i += {{Threads}}u)
            {
                uint4 cmd = _spineCommands()[i];
                uint op = cmd.y & 255u, type = (cmd.y >> 8u) & 255u, j;
                if (op == SPINE_OP_DELETE) { deleted = true; continue; }
                if ((op != SPINE_OP_REL_ADD && op != SPINE_OP_REL_REMOVE) || type >= _spineRelationCount) continue;
                SpineRel r = _spineRel(type);
                InterlockedAdd(r.works()[{{SpineRelations.CommandsWord}}], 1u, j);
                if (j < r.works()[{{SpineRelations.CapacityWord}}]) r.gather()[j] = i;
            }
            for (uint type = 0u; deleted && type < _spineRelationCount; type++) _spineRel(type).works()[{{SpineRelations.DeletedWord}}] = 1u;
            DeviceMemoryBarrierWithGroupSync();
            for (uint type = 0u; t == 0u && type < _spineRelationCount; type++)
            {
                SpineRel r = _spineRel(type);
                uint need = r.head()[0] + r.works()[{{SpineRelations.CommandsWord}}];
                if (need > r.works()[{{SpineRelations.CapacityWord}}])
                    _spineHold(SPINE_PB_ROOM, SPINE_ERR_RELATIONS, (type << {{SpineRelations.ErrorOrdinalShift}}u) | min(need, {{SpineRelations.ErrorRequestMask}}u));
            }
        }

        """;

    /// <summary>The commands' records' bitonic sort over the next power of two up, every thread of the workgroup; sentinels last.</summary>
    private static string Sort => $$"""
        bool _spineRelBefore(uint4 a, uint4 b)
        {
            if (a.x != b.x) return a.x < b.x;
            if (a.y != b.y) return a.y < b.y;
            return a.z < b.z;
        }
        bool _spineRelKeyBefore(uint ao, uint ak, uint bo, uint bk) { return ao < bo || (ao == bo && ak < bk); }
        void _spineRelSort(uint4* buf, uint n, uint t)
        {
            uint size = 1u;
            while (size < n) size <<= 1u;
            for (uint i = n + t; i < size; i += {{Threads}}u) buf[i] = uint4(0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, SPINE_NONE);
            DeviceMemoryBarrierWithGroupSync();
            for (uint k = 2u; k <= size; k <<= 1u)
            {
                for (uint j = k >> 1u; j > 0u; j >>= 1u)
                {
                    for (uint i = t; i < size; i += {{Threads}}u)
                    {
                        uint l = i ^ j;
                        if (l <= i) continue;
                        uint4 x = buf[i], y = buf[l];
                        if (_spineRelBefore(y, x) == ((i & k) == 0u)) { buf[i] = y; buf[l] = x; }
                    }
                    DeviceMemoryBarrierWithGroupSync();
                }
            }
        }
        """;

    /// <summary>
    /// One type's playback: its commands sorted, its rows merged in, resolved, compacted and copied back. Where a record
    /// is decided the relation's change streams are raised, for a row that appeared or vanished (not one whose value was
    /// replaced); a dead owner raises nothing, as its rows vanish with it.
    /// </summary>
    private static string Play => $$"""

        static const uint SPINE_REL_COMMAND = 0x80000000u;
        void _spineRelPlay(SpineRel r, uint t)
        {
            uint* work = r.works();
            uint capacity = work[{{SpineRelations.CapacityWord}}];
            uint4* sorted = (uint4*)(work + {{SpineRelations.WorkWords}}u);
            uint4* recs = sorted + capacity;
            uint* gather = r.gather();
            uint* scan = gather + capacity;
            uint4* cmds = _spineCommands();
            uint n = r.head()[0], m = work[{{SpineRelations.CommandsWord}}];
            if (m == 0u && work[{{SpineRelations.DeletedWord}}] == 0u) return;
            if (t == 0u && r.index != 0u) _spineIndexMarkAt(r.index);
            uint total = n + m;
            for (uint j = t; j < m; j += {{Threads}}u)
            {
                uint4 cmd = cmds[gather[j]];
                uint key = (cmd.y & 255u) == SPINE_OP_REL_ADD ? ((uint*)(_spineValuesAt() + uint64_t(cmd.w)))[r.key] : cmd.w;
                sorted[j] = uint4(cmd.x, key, SPINE_REL_COMMAND | j, 0u);
            }
            DeviceMemoryBarrierWithGroupSync();
            if (m > 1u) _spineRelSort(sorted, m, t);

            // Merged: a row goes past the commands keyed before it, a command past the rows keyed up to it.
            for (uint i = t; i < n; i += {{Threads}}u)
            {
                uint owner = r.ownerOf(i), key = r.keyOf(i), lo = 0u, hi = m;
                while (lo < hi)
                {
                    uint mid = (lo + hi) >> 1u;
                    if (_spineRelKeyBefore(sorted[mid].x, sorted[mid].y, owner, key)) lo = mid + 1u; else hi = mid;
                }
                recs[i + lo] = uint4(owner, key, i, 0u);
            }
            for (uint j = t; j < m; j += {{Threads}}u)
            {
                uint4 rec = sorted[j];
                uint lo = 0u, hi = n;
                while (lo < hi)
                {
                    uint mid = (lo + hi) >> 1u;
                    if (_spineRelKeyBefore(rec.x, rec.y, r.ownerOf(mid), r.keyOf(mid))) hi = mid; else lo = mid + 1u;
                }
                recs[j + lo] = rec;
            }
            DeviceMemoryBarrierWithGroupSync();

            // The first record of each (owner, key) decides: the command recorded last, else the row.
            for (uint s = t; s < total; s += {{Threads}}u)
            {
                uint owner = recs[s].x, key = recs[s].y, pick = SPINE_NONE;
                if (s == 0u || recs[s - 1u].x != owner || recs[s - 1u].y != key)
                {
                    uint row = SPINE_NONE, last = SPINE_NONE;
                    uint64_t best = 0ull;
                    for (uint g = s; g < total && recs[g].x == owner && recs[g].y == key; g++)
                    {
                        uint src = recs[g].z;
                        if (src < SPINE_REL_COMMAND) { row = src; continue; }
                        uint64_t q = _spineCmdSeq(cmds[gather[src & 0x7FFFFFFFu]]) + 1ull;
                        if (q > best) { best = q; last = src; }
                    }
                    pick = last == SPINE_NONE ? row : (cmds[gather[last & 0x7FFFFFFFu]].y & 255u) == SPINE_OP_REL_ADD ? last : SPINE_NONE;
                    // A link relation's dead target is found here by looking at every row after any delete.
                    if (pick != SPINE_NONE && (!_spineAlive(owner) || (r.link != 0u && !_spineAlive(key)))) pick = SPINE_NONE;
                    bool added = row == SPINE_NONE && pick != SPINE_NONE;
                    bool removed = row != SPINE_NONE && pick == SPINE_NONE && _spineAlive(owner);
                    if (added && r.added != SPINE_NONE) _spineRaiseRelation(r.added, r, owner, key, _spineRelValue(r, pick));
                    if (removed && r.removed != SPINE_NONE) _spineRaiseRelation(r.removed, r, owner, key, r.row(row));
                }
                recs[s].w = pick;
            }
            DeviceMemoryBarrierWithGroupSync();

            // Survivors compacted in order: a run of records a thread, counted, scanned, written to the spare rows.
            uint per = (total + {{Threads - 1}}u) / {{Threads}}u, lo = min(t * per, total), hi = min(lo + per, total), kept = 0u;
            for (uint s = lo; s < hi; s++) if (recs[s].w != SPINE_NONE) kept++;
            scan[t] = kept;
            DeviceMemoryBarrierWithGroupSync();
            if (t == 0u)
            {
                uint sum = 0u;
                for (uint u = 0u; u < {{Threads}}u; u++) { uint k = scan[u]; scan[u] = sum; sum += k; }
                work[{{SpineRelations.LeftWord}}] = sum;
            }
            DeviceMemoryBarrierWithGroupSync();
            uint at = scan[t];
            for (uint s = lo; s < hi; s++)
            {
                uint pick = recs[s].w;
                if (pick == SPINE_NONE) continue;
                uint* to = r.spareRow(at++);
                uint* from = _spineRelValue(r, pick);
                for (uint w = 0u; w < r.value; w++) to[w] = from[w];
                to[r.owner] = recs[s].x;
            }
            DeviceMemoryBarrierWithGroupSync();
            uint count = work[{{SpineRelations.LeftWord}}];
            if (m > 0u || count != n)
                for (uint i = t; i < count; i += {{Threads}}u)
                    for (uint w = 0u; w < r.words; w++) r.row(i)[w] = r.spareRow(i)[w];
            DeviceMemoryBarrierWithGroupSync();
            if (t == 0u) r.head()[0] = count;
        }
        /// The value a decided record has: a row's, or a gathered command's.
        uint* _spineRelValue(SpineRel r, uint pick)
        {
            if (pick < SPINE_REL_COMMAND) return r.row(pick);
            return (uint*)(_spineValuesAt() + uint64_t(_spineCommands()[r.gather()[pick & 0x7FFFFFFFu]].w));
        }

        """;
}
