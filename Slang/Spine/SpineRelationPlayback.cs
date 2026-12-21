using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;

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
/// id and key.
/// </summary>
internal static class SpineRelationPlayback
{
    private const int Threads = SpinePlan.PlaybackThreads;

    public static string Source(SpineSlots slots)
    {
        IReadOnlyList<SpineRelationSlot> relations = slots.Relations;
        var sb = new StringBuilder(4096);
        if (relations.Count > 0)
            sb.AppendLine(Sort);
        foreach (SpineRelationSlot rel in relations)
            sb.AppendLine(Type(rel, slots));
        sb.AppendLine(Room(relations));
        sb.AppendLine("void _spineRelationsPlayback(uint t)\n{");
        foreach (SpineRelationSlot rel in relations)
            sb.AppendLine($"    {SpineRelations.Playback(rel.Name)}(t);");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>The sweep of the commands, and the hold when a type hasn't room for its rows and theirs.</summary>
    private static string Room(IReadOnlyList<SpineRelationSlot> relations)
    {
        var sb = new StringBuilder("void _spineRelationsRoom(uint t)\n{\n");
        if (relations.Count == 0)
            return sb.Append('}').ToString();
        static string Work(SpineRelationSlot rel, int word) => $"{SpineRelations.Work(rel.Name)}()[{word}]";
        foreach (SpineRelationSlot rel in relations)
            sb.AppendLine($"    if (t == 0u) {{ {Work(rel, SpineRelations.CommandsWord)} = 0u; {Work(rel, SpineRelations.DeletedWord)} = 0u; }}");
        sb.AppendLine($$"""
                DeviceMemoryBarrierWithGroupSync();
                uint commands = min(_spineWorld()->cmdCount, SPINE_CMDS);
                bool deleted = false;
                for (uint i = t; i < commands; i += {{Threads}}u)
                {
                    uint4 cmd = _spineCommands()[i];
                    uint op = cmd.y & 255u, j;
                    if (op == SPINE_OP_DELETE) { deleted = true; continue; }
                    if (op != SPINE_OP_REL_ADD && op != SPINE_OP_REL_REMOVE) continue;
                    switch ((cmd.y >> 8u) & 255u)
                    {
            """);
        foreach (SpineRelationSlot rel in relations)
            sb.AppendLine($"        case {rel.Ordinal}u: InterlockedAdd({Work(rel, SpineRelations.CommandsWord)}, 1u, j); if (j < {Work(rel, SpineRelations.CapacityWord)}) {SpineRelations.Gather(rel.Name)}()[j] = i; break;");
        sb.AppendLine("        default: break;\n        }\n    }");
        foreach (SpineRelationSlot rel in relations)
            sb.AppendLine($"    if (deleted) {Work(rel, SpineRelations.DeletedWord)} = 1u;");
        sb.AppendLine("    DeviceMemoryBarrierWithGroupSync();\n    if (t != 0u) return;");
        foreach (SpineRelationSlot rel in relations)
            sb.AppendLine($$"""
                    {
                        uint need = {{SpineRelations.Count(rel.Name)}}() + {{Work(rel, SpineRelations.CommandsWord)}};
                        if (need > {{Work(rel, SpineRelations.CapacityWord)}})
                            _spineHold(SPINE_PB_ROOM, SPINE_ERR_RELATIONS, ({{rel.Ordinal}}u << {{SpineRelations.ErrorOrdinalShift}}u) | min(need, {{SpineRelations.ErrorRequestMask}}u));
                    }
                """);
        return sb.Append('}').ToString();
    }

    /// <summary>The commands' records' bitonic sort over the next power of two up, every thread of the workgroup; sentinels last.</summary>
    private static readonly string Sort = $$"""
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

    /// <summary>One type's playback: its commands sorted, its rows merged in, resolved, compacted and copied back.</summary>
    private static string Type(SpineRelationSlot rel, SpineSlots slots)
    {
        string n = rel.Name;
        // A record's source: a row's index, or with this bit a command's place among the gathered ones.
        const string isCommand = "0x80000000u";
        string commandValue = $"*({n}*)(_spineValuesAt() + uint64_t(cmds[gather[pick & 0x7FFFFFFFu]].w))";
        // Seam (worker 4's incoming-link index): a link relation's dead target is found here by looking at every row
        // after any delete; an index of incoming links would visit only the rows aimed at the despawned.
        string live = rel.Link ? " && _spineAlive(key)" : "";
        string quiet = $"0x{SpineChangeEvents.SuppressedStep:X8}u";
        string emit = Events(rel, slots, commandValue, quiet);
        string mark = slots.Indexes.Any(i => i.ComponentKind < 0 && i.Name == n) ? $"if (t == 0u) _spineIndexMark_{n}();" : "";
        return $$"""
            void {{SpineRelations.Playback(n)}}(uint t)
            {
                uint* work = {{SpineRelations.Work(n)}}();
                uint capacity = work[{{SpineRelations.CapacityWord}}];
                uint4* sorted = (uint4*)(work + {{SpineRelations.WorkWords}}u);
                uint4* recs = sorted + capacity;
                uint* gather = {{SpineRelations.Gather(n)}}();
                uint* scan = gather + capacity;
                {{SpineRelations.Row(n)}}* rows = {{SpineRelations.Rows(n)}}();
                {{SpineRelations.Row(n)}}* spare = {{SpineRelations.Spare(n)}}();
                uint4* cmds = _spineCommands();
                uint n = {{SpineRelations.Count(n)}}(), m = work[{{SpineRelations.CommandsWord}}];
                bool deletes = work[{{SpineRelations.DeletedWord}}] != 0u;
                if (m == 0u && !deletes) return;
                {{mark}}
                uint total = n + m;
                for (uint j = t; j < m; j += {{Threads}}u)
                {
                    uint4 cmd = cmds[gather[j]];
                    uint key = (cmd.y & 255u) == SPINE_OP_REL_ADD ? {{SpineRelations.KeyOf(rel, $"(*({n}*)(_spineValuesAt() + uint64_t(cmd.w))).{rel.Key}")}} : cmd.w;
                    sorted[j] = uint4(cmd.x, key, {{isCommand}} | j, 0u);
                }
                DeviceMemoryBarrierWithGroupSync();
                if (m > 1u) _spineRelSort(sorted, m, t);

                // Merged: a row goes past the commands keyed before it, a command past the rows keyed up to it.
                for (uint i = t; i < n; i += {{Threads}}u)
                {
                    uint owner = rows[i].owner, key = _spineRelKeyAt_{{n}}(i), lo = 0u, hi = m;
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
                        if (_spineRelKeyBefore(rec.x, rec.y, rows[mid].owner, _spineRelKeyAt_{{n}}(mid))) hi = mid; else lo = mid + 1u;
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
                            if (src < {{isCommand}}) { row = src; continue; }
                            uint64_t q = _spineCmdSeq(cmds[gather[src & 0x7FFFFFFFu]]) + 1ull;
                            if (q > best) { best = q; last = src; }
                        }
                        pick = last == SPINE_NONE ? row : (cmds[gather[last & 0x7FFFFFFFu]].y & 255u) == SPINE_OP_REL_ADD ? last : SPINE_NONE;
                        if (pick != SPINE_NONE && !(_spineAlive(owner){{live}})) pick = SPINE_NONE;
            {{emit}}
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
                    spare[at].owner = recs[s].x;
                    spare[at].value = pick < {{isCommand}} ? rows[pick].value : {{commandValue}};
                    at++;
                }
                DeviceMemoryBarrierWithGroupSync();
                uint count = work[{{SpineRelations.LeftWord}}];
                if (m > 0u || count != n)
                    for (uint i = t; i < count; i += {{Threads}}u) rows[i] = spare[i];
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u) {{SpineRelations.Head(n)}}()[0] = count;
            }
            """;
    }

    /// <summary>
    /// Inside the deciding branch (where <c>row</c>, <c>pick</c>, <c>owner</c> and normalized <c>key</c> are in scope):
    /// raise the relation's consumed Added / Removed streams for a row that appeared or vanished (not one whose value
    /// was replaced), ordered by recording step, owner and key. A dead owner raises nothing, as its rows vanish with it.
    /// </summary>
    private static string Events(SpineRelationSlot rel, SpineSlots slots, string commandValue, string quiet)
    {
        SpineEventSlot? added = slots.Events.FirstOrDefault(e => e.Change == ChangeEventKind.RelationAdded && e.Subject == rel.Name);
        SpineEventSlot? removed = slots.Events.FirstOrDefault(e => e.Change == ChangeEventKind.RelationRemoved && e.Subject == rel.Name);
        if (added is null && removed is null)
            return "";
        var sb = new StringBuilder();
        if (added is { } a)
        {
            sb.Append($$"""
                        if (row == SPINE_NONE && pick != SPINE_NONE && _spineStep != {{quiet}})
                        {
                            {{a.RowType}} _ev = ({{a.RowType}})0;
                            _ev.entity = { owner, _spineNodes()[owner].rev };
                            _ev.key = ({{commandValue}}).{{rel.Key}};
                            _ev.value = {{commandValue}};
                            {{SpineEvents.EmitKeyFn(a.Identifier)}}(_ev, _spineStep, owner, key);
                        }
                """);
        }
        if (removed is { } r)
        {
            sb.Append($$"""
                        if (row != SPINE_NONE && pick == SPINE_NONE && _spineAlive(owner) && _spineStep != {{quiet}})
                        {
                            {{r.RowType}} _ev = ({{r.RowType}})0;
                            _ev.entity = { owner, _spineNodes()[owner].rev };
                            _ev.key = rows[row].value.{{rel.Key}};
                            _ev.old = rows[row].value;
                            {{SpineEvents.EmitKeyFn(r.Identifier)}}(_ev, _spineStep, owner, key);
                        }
                """);
        }
        return sb.ToString().TrimEnd('\n') + "\n";
    }
}
