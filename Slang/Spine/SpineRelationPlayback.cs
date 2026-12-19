using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Relations' part of playback (<see cref="SpinePlaybackCodegen"/>, after values, every thread of its one workgroup):
/// Friflo's <c>AddRelation</c>, <c>RemoveRelation</c> and, for a deleted entity, <c>RemoveEntityRelations</c> and a
/// link relation's <c>RemoveLinksWithTarget</c>. One sweep gathers each type's commands and sees whether anything was
/// deleted. Then, a type at a time: its rows (already in order) and its commands become sort records keyed by
/// (owner, key, source); with commands they are sorted; the first record of each (owner, key) decides, the command
/// recorded last winning over the row (an add's value replaces it, a remove drops it); a dead owner, or a link
/// relation's dead target, drops it too; the survivors are compacted, still in order, and copied back. A type with no
/// commands on a playback that deleted nothing is left alone; one with only deletes skips the sort. A row that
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
        sb.AppendLine("void _spineRelationsPlayback(uint t)\n{");
        if (relations.Count > 0)
        {
            sb.AppendLine($$"""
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
                sb.AppendLine($"        case {rel.Ordinal}u: InterlockedAdd({SpineRelations.Work(rel.Name)}()[0], 1u, j); if (j < {rel.Capacity}u) {SpineRelations.Gather(rel.Name)}()[j] = i; break;");
            sb.AppendLine("        default: break;\n        }\n    }");
            sb.AppendLine("    if (deleted)\n    {");
            foreach (SpineRelationSlot rel in relations)
                sb.AppendLine($"        {SpineRelations.Work(rel.Name)}()[2] = 1u;");
            sb.AppendLine("    }\n    DeviceMemoryBarrierWithGroupSync();");
            foreach (SpineRelationSlot rel in relations)
                sb.AppendLine($"    {SpineRelations.Playback(rel.Name)}(t);");
        }
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>The records' bitonic sort over the next power of two up, every thread of the workgroup; sentinels last.</summary>
    private static readonly string Sort = $$"""
        bool _spineRelBefore(uint4 a, uint4 b)
        {
            if (a.x != b.x) return a.x < b.x;
            if (a.y != b.y) return a.y < b.y;
            return a.z < b.z;
        }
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

    /// <summary>One type's playback: records, sort, resolve, compact, copy back; the cap words raised loudly.</summary>
    private static string Type(SpineRelationSlot rel, SpineSlots slots)
    {
        string n = rel.Name, c = $"{rel.Capacity}u";
        string fail = $"({rel.Ordinal}u << {SpineRelations.ErrorOrdinalShift}u)";
        string commandValue = $"*({n}*)(_spineValuesAt() + uint64_t(cmds[gather[pick - {c}]].w))";
        // Seam (worker 4's incoming-link index): a link relation's dead target is found here by looking at every row
        // after any delete; an index of incoming links would visit only the rows aimed at the despawned.
        string live = rel.Link ? " && _spineAlive(key)" : "";
        string quiet = $"0x{SpineChangeEvents.SuppressedStep:X8}u";
        string emit = Events(rel, slots, c, commandValue, quiet);
        string mark = slots.Indexes.Any(i => i.ComponentKind < 0 && i.Name == n) ? $"if (t == 0u) _spineIndexMark_{n}();" : "";
        return $$"""
            void {{SpineRelations.Playback(n)}}(uint t)
            {
                uint* work = {{SpineRelations.Work(n)}}();
                uint4* recs = (uint4*)(work + 4u);
                uint* gather = {{SpineRelations.Gather(n)}}();
                uint* scan = gather + {{c}};
                {{SpineRelations.Row(n)}}* rows = {{SpineRelations.Rows(n)}}();
                {{SpineRelations.Row(n)}}* spare = {{SpineRelations.Spare(n)}}();
                uint4* cmds = _spineCommands();
                uint n = {{SpineRelations.Count(n)}}(), requested = work[0];
                bool deletes = work[2] != 0u;
                if (requested == 0u && !deletes) return;
                {{mark}}
                uint m = min(requested, {{c}});
                if (t == 0u && requested > {{c}}) _spineFail(SPINE_ERR_RELATIONS, {{fail}} | {{SpineRelations.ErrorCommands}}u | min(requested, {{SpineRelations.ErrorRequestMask}}u));
                uint total = n + m;
                for (uint i = t; i < n; i += {{Threads}}u) recs[i] = uint4(rows[i].owner, _spineRelKeyAt_{{n}}(i), i, 0u);
                for (uint j = t; j < m; j += {{Threads}}u)
                {
                    uint4 cmd = cmds[gather[j]];
                    uint key = (cmd.y & 255u) == SPINE_OP_REL_ADD ? {{SpineRelations.KeyOf(rel, $"(*({n}*)(_spineValuesAt() + uint64_t(cmd.w))).{rel.Key}")}} : cmd.w;
                    recs[n + j] = uint4(cmd.x, key, {{c}} + j, 0u);
                }
                DeviceMemoryBarrierWithGroupSync();
                if (m > 0u) _spineRelSort(recs, total, t);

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
                            if (src < {{c}}) { row = src; continue; }
                            uint64_t q = _spineCmdSeq(cmds[gather[src - {{c}}]]) + 1ull;
                            if (q > best) { best = q; last = src; }
                        }
                        pick = last == SPINE_NONE ? row : (cmds[gather[last - {{c}}]].y & 255u) == SPINE_OP_REL_ADD ? last : SPINE_NONE;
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
                    work[1] = sum;
                }
                DeviceMemoryBarrierWithGroupSync();
                uint at = scan[t];
                for (uint s = lo; s < hi; s++)
                {
                    uint pick = recs[s].w;
                    if (pick == SPINE_NONE) continue;
                    if (at < {{c}}) { spare[at].owner = recs[s].x; spare[at].value = pick < {{c}} ? rows[pick].value : {{commandValue}}; }
                    at++;
                }
                DeviceMemoryBarrierWithGroupSync();
                uint count = work[1];
                if (t == 0u && count > {{c}}) _spineFail(SPINE_ERR_RELATIONS, {{fail}} | min(count, {{SpineRelations.ErrorRequestMask}}u));
                count = min(count, {{c}});
                if (m > 0u || count != n)
                    for (uint i = t; i < count; i += {{Threads}}u) rows[i] = spare[i];
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u) { {{SpineRelations.Head(n)}}()[0] = count; work[0] = 0u; work[1] = 0u; work[2] = 0u; }
            }
            """;
    }

    /// <summary>
    /// Inside the deciding branch (where <c>row</c>, <c>pick</c>, <c>owner</c> and normalized <c>key</c> are in scope):
    /// raise the relation's consumed Added / Removed streams for a row that appeared or vanished (not one whose value
    /// was replaced), ordered by recording step, owner and key. A dead owner raises nothing, as its rows vanish with it.
    /// </summary>
    private static string Events(SpineRelationSlot rel, SpineSlots slots, string c, string commandValue, string quiet)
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
