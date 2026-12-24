using System.Collections.Generic;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The load half of the scene step (<see cref="SpineScene"/>): validates a staged <c>.xscene</c> file in parallel (one
/// workgroup of 1024, an entity a thread), then spawns and applies its entities in batches across frames, bounded by the
/// world's command and value caps. Unknown components, tags, relations and fields are skipped rather than failing the
/// load; a record that doesn't match the format is refused with the entity and word where it went wrong. All recorded
/// changes go through the ordinary command stream, so change events fire as gameplay.
/// </summary>
internal static class SpineSceneLoad
{
    public static void Emit(StringBuilder sb, SpineSceneCode code)
    {
        EmitTypes(sb);
        sb.AppendLine("""
            uint _spineSceneCheckFields(uint* p, uint at, uint end, uint ec, out uint bad, out uint badAt)
            {
                bad = 0u; badAt = at;
                if (at >= end) { bad = SC_FMT_BOUNDS; return end + 1u; }
                uint count = p[at];
                at++;
                for (uint i = 0u; i < count; i++)
                {
                    uint nameAt = at;
                    at = _spineSceneNextIn(p, at, end);
                    if (at > end) { bad = SC_FMT_BOUNDS; badAt = nameAt; return end + 1u; }
                    uint typeAt = at;
                    at = _spineSceneNextIn(p, at, end);
                    if (at > end) { bad = SC_FMT_BOUNDS; badAt = typeAt; return end + 1u; }
                    if (at >= end) { bad = SC_FMT_BOUNDS; badAt = at; return end + 1u; }
                    uint wc = p[at];
                    uint valueAt = at + 1u;
                    if (wc > end - valueAt) { bad = SC_FMT_FIELDWORDS; badAt = at; return end + 1u; }
                    uint expected = _spineSceneKnownTypeWords(p, typeAt);
                    if (expected != 0u && (wc == 0u || wc % expected != 0u)) { bad = SC_FMT_FIELDWORDS; badAt = at; return end + 1u; }
                    if (_spineSceneType_Entity(p, typeAt))
                        for (uint _l = 0u; _l < wc; _l++)
                            if (p[valueAt + _l] > ec) { bad = SC_FMT_LINK; badAt = valueAt + _l; return end + 1u; }
                    at = valueAt + wc;
                }
                return at;
            }
            uint _spineSceneCheckNamedFields(uint* p, uint at, uint end, uint ec, out uint bad, out uint badAt)
            {
                bad = 0u; badAt = at;
                uint nameAt = at;
                at = _spineSceneNextIn(p, at, end);
                if (at > end) { bad = SC_FMT_BOUNDS; badAt = nameAt; return end + 1u; }
                return _spineSceneCheckFields(p, at, end, ec, bad, badAt);
            }
            void _spineSceneCheckRecord(uint* p, uint start, uint end, uint index, uint ec, out uint bad, out uint badAt)
            {
                bad = 0u; badAt = start;
                if (end < start || end - start < 7u) { bad = SC_FMT_RECORD; return; }
                uint at = start;
                if (p[at] != index + 1u) { bad = SC_FMT_LOCALID; badAt = at; return; }
                at++;
                if (p[at] > ec) { bad = SC_FMT_LINK; badAt = at; return; }
                at += 3u;
                if (at >= end) { bad = SC_FMT_BOUNDS; badAt = at; return; }
                uint cn = p[at];
                at++;
                for (uint i = 0u; i < cn; i++)
                {
                    at = _spineSceneCheckNamedFields(p, at, end, ec, bad, badAt);
                    if (bad != 0u) return;
                }
                if (at >= end) { bad = SC_FMT_BOUNDS; badAt = at; return; }
                uint tn = p[at];
                at++;
                for (uint i = 0u; i < tn; i++)
                {
                    uint nameAt = at;
                    at = _spineSceneNextIn(p, at, end);
                    if (at > end) { bad = SC_FMT_BOUNDS; badAt = nameAt; return; }
                }
                if (at >= end) { bad = SC_FMT_BOUNDS; badAt = at; return; }
                uint rn = p[at];
                at++;
                for (uint i = 0u; i < rn; i++)
                {
                    at = _spineSceneCheckNamedFields(p, at, end, ec, bad, badAt);
                    if (bad != 0u) return;
                }
                if (at != end) { bad = at < end ? SC_FMT_EXTRA : SC_FMT_BOUNDS; badAt = at; }
            }
            """);
        EmitValidate(sb, code);
        SpineSceneLink.Emit(sb);
        SpineSceneApply.Emit(sb, code);
    }

    private static void EmitTypes(StringBuilder sb)
    {
        foreach ((string name, int _) in SpineSavedTypes.Leaves)
        {
            List<uint> encoded = SpineSceneCode.EncodeString(name);
            sb.AppendLine($"bool _spineSceneType_{name}(uint* p, uint at)");
            sb.AppendLine("{");
            sb.AppendLine($"    if (p[at] != {encoded[0]}u) return false;");
            for (int k = 1; k < encoded.Count; k++)
                sb.AppendLine($"    if (p[at + {k}u] != 0x{encoded[k]:X8}u) return false;");
            sb.AppendLine("    return true;");
            sb.AppendLine("}");
        }
        sb.AppendLine("uint _spineSceneKnownTypeWords(uint* p, uint at)");
        sb.AppendLine("{");
        foreach ((string name, int words) in SpineSavedTypes.Leaves)
            sb.AppendLine($"    if (_spineSceneType_{name}(p, at)) return {words}u;");
        sb.AppendLine("    return 0u;");
        sb.AppendLine("}");
    }

    private static void EmitValidate(StringBuilder sb, SpineSceneCode code)
    {
        sb.AppendLine($$"""
            void _spineSceneValidate(uint t)
            {
                uint* st = _spineSceneScratch();
                uint* ob = _spineOutbox_{{SpineScene.Outbox}}();
                uint num = st[SC_ST_NUM], scene = st[SC_ST_SCENE], op = st[SC_ST_OP], parent = st[SC_ST_PARENT];
                uint total = st[SC_ST_TOTAL], cap = st[SC_ST_CAP];
                uint* p = st + SC_SCRATCH_BASE;
                if (t == 0u)
                {
                    uint ec = total >= SC_FILE_HEADER_WORDS ? p[3] : 0u;
                    uint recordsAt = total >= SC_FILE_HEADER_WORDS ? p[5] : 0u;
                    uint expectedAt = SC_FILE_HEADER_WORDS + ec + 1u;
                    bool headerOk = true;
                    if (total < 1u || p[0] != SC_FILE_MAGIC)
                    {
                        _spineSceneError(ob, num, scene, SC_ERR_FORMAT, SC_FMT_NOTASCENE, 0u, 0u, 0u);
                        headerOk = false;
                    }
                    else if (total < SC_FILE_HEADER_WORDS)
                    {
                        _spineSceneError(ob, num, scene, SC_ERR_FORMAT, SC_FMT_HEADER, 0u, 0u, 0u);
                        headerOk = false;
                    }
                    else if (p[1] != SC_FILE_VERSION)
                    {
                        _spineSceneError(ob, num, scene, SC_ERR_FORMAT, SC_FMT_VERSION, p[1], 0u, 0u);
                        headerOk = false;
                    }
                    else if (p[2] != total)
                    {
                        _spineSceneError(ob, num, scene, SC_ERR_FORMAT, SC_FMT_TOTALWORDS, p[2], total, 0u);
                        headerOk = false;
                    }
                    else if (total <= SC_FILE_HEADER_WORDS || ec > (total - SC_FILE_HEADER_WORDS - 1u) / 8u)
                    {
                        _spineSceneError(ob, num, scene, SC_ERR_FORMAT, SC_FMT_HEADER, ec, total, 0u);
                        headerOk = false;
                    }
                    else if (recordsAt != expectedAt || recordsAt > total)
                    {
                        _spineSceneError(ob, num, scene, SC_ERR_FORMAT, SC_FMT_OFFSETS, 0u, recordsAt, expectedAt);
                        headerOk = false;
                    }
                    else if (p[SC_FILE_HEADER_WORDS] != recordsAt)
                    {
                        _spineSceneError(ob, num, scene, SC_ERR_FORMAT, SC_FMT_OFFSETS, 1u, p[SC_FILE_HEADER_WORDS], recordsAt);
                        headerOk = false;
                    }
                    else if (p[SC_FILE_HEADER_WORDS + ec] != total)
                    {
                        _spineSceneError(ob, num, scene, SC_ERR_FORMAT, SC_FMT_OFFSETS, ec, p[SC_FILE_HEADER_WORDS + ec], total);
                        headerOk = false;
                    }
                    else if (ec > SPINE_ENTITIES)
                    {
                        _spineSceneError(ob, num, scene, SC_ERR_ENTITYLIMIT, ec, SPINE_ENTITIES, 0u, 0u);
                        headerOk = false;
                    }
                    else if (op == SC_OP_INSTANCE && parent != 0u && (parent >= SPINE_ENTITIES || !_spineAlive(parent)))
                    {
                        _spineSceneError(ob, num, scene, SC_ERR_PARENTDEAD, parent, 0u, 0u, 0u);
                        headerOk = false;
                    }
                    else if (SC_SCRATCH_BASE + total + 4u * ec > cap)
                    {
                        _spineSceneNeedScratch(ob, num, scene, SC_SCRATCH_BASE + total + 4u * ec);
                        headerOk = false;
                    }
                    if (headerOk)
                    {
                        st[SC_ST_EC] = ec;
                        st[SC_ST_FILESCENE] = p[4];
                        st[SC_ST_EFFECTIVE] = scene != 0u ? scene : p[4];
                        st[SC_ST_MAP] = SC_SCRATCH_BASE + total;
                        st[SC_ST_ERR] = 0xFFFFFFFFu;
                    }
                    else
                    {
                        st[SC_ST_PHASE] = 0u;
                    }
                }
                DeviceMemoryBarrierWithGroupSync();
                if (st[SC_ST_PHASE] != SC_PHASE_RECEIVE) return;
                uint ec = st[SC_ST_EC], recordsAt = SC_FILE_HEADER_WORDS + ec + 1u;
                uint* map = (uint*)(st + st[SC_ST_MAP]);
                for (uint i = t; i < ec; i += SC_THREADS)
                {
                    uint start = p[SC_FILE_HEADER_WORDS + i], end = p[SC_FILE_HEADER_WORDS + i + 1u];
                    uint fail = 0u;
                    if (end < start || start < recordsAt || end > total)
                    {
                        fail = (min(start, 0xFFFFFFu) << 8u) | SC_FMT_OFFSETS;
                    }
                    else
                    {
                        uint bad = 0u, badAt = 0u;
                        _spineSceneCheckRecord(p, start, end, i, ec, bad, badAt);
                        if (bad != 0u)
                            fail = (min(badAt - start, 0xFFFFFFu) << 8u) | (bad & 0xFFu);
                    }
                    map[i] = fail;
                    if (fail != 0u)
                    {
                        uint prev;
                        InterlockedMin(st[SC_ST_ERR], i, prev);
                    }
                }
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u)
                {
                    uint err = st[SC_ST_ERR];
                    if (err != 0xFFFFFFFFu)
                    {
                        uint m = map[err];
                        _spineSceneError(ob, num, scene, SC_ERR_FORMAT, m & 0xFFu, err, m >> 8u, 0u);
                        st[SC_ST_PHASE] = 0u;
                    }
                    else
                    {
                        st[SC_ST_SPAWN] = 0u;
                        st[SC_ST_APPLY] = 0u;
                        st[SC_ST_PHASE] = SC_PHASE_SPAWN;
                    }
                }
            }
            """);
    }
}
