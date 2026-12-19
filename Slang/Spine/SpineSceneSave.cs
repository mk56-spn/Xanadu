using System.Collections.Generic;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The save half of the scene step (<see cref="SpineScene"/>): starting a save lists the scene's entities through the
/// <c>SceneId</c> index into scratch (ids sorted as the index orders them), computes every record's word count and the
/// offset table's prefix sums in parallel (one workgroup of 1024), then writes every record into the file image in the
/// same frame. The captured image lives in scratch (not part of a snapshot), and later frames stream it one chunk a
/// frame into the outbox, so structural changes to the scene while streaming never reach the file: it is one frame's
/// picture of the scene. A seek request makes it write a missed chunk again.
/// </summary>
internal static class SpineSceneSave
{
    public static void Emit(StringBuilder sb, SpineSceneCode code)
    {
        sb.AppendLine("groupshared uint _spineSceneScan[1024];");
        sb.AppendLine("groupshared uint _spineSceneBase[1024];");
        sb.AppendLine("groupshared uint _spineSceneTotal;");
        sb.AppendLine("groupshared uint _spineSceneOver;");
        EmitEntityWords(sb, code);
        EmitWriteEntity(sb, code);
        EmitStart(sb, code);
        EmitChunk(sb, code);
    }

    /// <summary>The record's word count: the fixed header, each present saved component, tag and in-scene relation row.</summary>
    private static void EmitEntityWords(StringBuilder sb, SpineSceneCode code)
    {
        sb.AppendLine("uint _spineSceneEntityWords(uint scene, uint* ids, uint n, uint id)");
        sb.AppendLine("{");
        sb.AppendLine("    uint w = 3u;");
        sb.AppendLine("    w += 1u;");
        foreach (SceneComponentCode comp in code.Components)
            sb.AppendLine($"    if (_spineHas_{comp.Emitted}(id)) w += {ComponentWords(code, comp)}u;");
        sb.AppendLine("    w += 1u;");
        foreach (SceneTagCode tag in code.Tags)
            sb.AppendLine($"    if (_spineHas_{tag.Emitted}(id)) w += {SpineSceneCode.EncodedWords(tag.Show)}u;");
        sb.AppendLine("    w += 1u;");
        foreach (SceneRelationCode rel in code.Relations)
        {
            sb.AppendLine("    {");
            sb.AppendLine($"        {SpineRelations.Range(rel.Emitted)} _rg = _spineRelations_{rel.Emitted}(id);");
            sb.AppendLine("        for (uint _k = 0u; _k < _rg.count; _k++)");
            sb.AppendLine("        {");
            sb.AppendLine($"            {rel.Emitted} _rv = _rg[_k];");
            if (rel.Link)
                sb.AppendLine($"            if (_spineSceneLocalIn(ids, n, _rv.{rel.Key}.id) == 0u) continue;");
            sb.AppendLine($"            w += {RelationWords(code, rel)}u;");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
        }
        sb.AppendLine("    return w;");
        sb.AppendLine("}");
    }

    private static int ComponentWords(SpineSceneCode code, SceneComponentCode comp) =>
        SpineSceneCode.EncodedWords(comp.Show) + 1 + FieldsWords(code, comp.Fields);

    private static int RelationWords(SpineSceneCode code, SceneRelationCode rel) =>
        SpineSceneCode.EncodedWords(rel.Show) + 1 + FieldsWords(code, rel.Fields);

    private static int FieldsWords(SpineSceneCode code, IReadOnlyList<SceneFieldCode> fields)
    {
        int words = 0;
        foreach (SceneFieldCode field in fields)
            words += SpineSceneCode.EncodedWords(field.Name) + SpineSceneCode.EncodedWords(field.Type) + 1 + SpineSavedFields.Words(field.Type);
        return words;
    }

    /// <summary>One entity's whole record, writing only the words that fall in <c>[chunkLo, chunkHi)</c> at their file positions.</summary>
    private static void EmitWriteEntity(StringBuilder sb, SpineSceneCode code)
    {
        sb.AppendLine("void _spineSceneWriteEntity(uint scene, uint* ids, uint n, uint id, uint local, uint parentLocal, uint childIndex, uint w, uint chunkLo, uint chunkHi, uint* o)");
        sb.AppendLine("{");
        PutExpr(sb, "local");
        PutExpr(sb, "parentLocal");
        PutExpr(sb, "childIndex");
        sb.AppendLine("    uint _cn = 0u;");
        foreach (SceneComponentCode comp in code.Components)
            sb.AppendLine($"    if (_spineHas_{comp.Emitted}(id)) _cn++;");
        PutExpr(sb, "_cn");
        foreach (SceneComponentCode comp in code.Components)
        {
            sb.AppendLine($"    if (_spineHas_{comp.Emitted}(id))");
            sb.AppendLine("    {");
            sb.AppendLine($"        {comp.Emitted} _c = *_spineAt_{comp.Emitted}(id);");
            PutString(sb, code, comp.Show);
            PutExpr(sb, $"{comp.Fields.Count}u");
            foreach (SceneFieldCode field in comp.Fields)
                EmitField(sb, code, field, $"_c.{field.Name}");
            sb.AppendLine("    }");
        }
        sb.AppendLine("    uint _tn = 0u;");
        foreach (SceneTagCode tag in code.Tags)
            sb.AppendLine($"    if (_spineHas_{tag.Emitted}(id)) _tn++;");
        PutExpr(sb, "_tn");
        foreach (SceneTagCode tag in code.Tags)
        {
            sb.AppendLine($"    if (_spineHas_{tag.Emitted}(id))");
            sb.AppendLine("    {");
            PutString(sb, code, tag.Show);
            sb.AppendLine("    }");
        }
        sb.AppendLine("    uint _rn = 0u;");
        foreach (SceneRelationCode rel in code.Relations)
        {
            sb.AppendLine("    {");
            sb.AppendLine($"        {SpineRelations.Range(rel.Emitted)} _rg = _spineRelations_{rel.Emitted}(id);");
            sb.AppendLine("        for (uint _k = 0u; _k < _rg.count; _k++)");
            sb.AppendLine("        {");
            sb.AppendLine($"            {rel.Emitted} _rv = _rg[_k];");
            if (rel.Link)
                sb.AppendLine($"            if (_spineSceneLocalIn(ids, n, _rv.{rel.Key}.id) == 0u) continue;");
            sb.AppendLine("            _rn++;");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
        }
        PutExpr(sb, "_rn");
        foreach (SceneRelationCode rel in code.Relations)
        {
            sb.AppendLine("    {");
            sb.AppendLine($"        {SpineRelations.Range(rel.Emitted)} _rg = _spineRelations_{rel.Emitted}(id);");
            sb.AppendLine("        for (uint _k = 0u; _k < _rg.count; _k++)");
            sb.AppendLine("        {");
            sb.AppendLine($"            {rel.Emitted} _rv = _rg[_k];");
            if (rel.Link)
                sb.AppendLine($"            if (_spineSceneLocalIn(ids, n, _rv.{rel.Key}.id) == 0u) continue;");
            PutString(sb, code, rel.Show);
            PutExpr(sb, $"{rel.Fields.Count}u");
            foreach (SceneFieldCode field in rel.Fields)
                EmitField(sb, code, field, $"_rv.{field.Name}");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
        }
        sb.AppendLine("}");
    }

    private static void EmitField(StringBuilder sb, SpineSceneCode code, SceneFieldCode field, string access)
    {
        PutString(sb, code, field.Name);
        PutString(sb, code, field.Type);
        PutExpr(sb, $"{SpineSavedFields.Words(field.Type)}u");
        foreach (string word in SpineSceneCode.WordExprs(field.Type, access, id => $"_spineSceneLocalIn(ids, n, {id})"))
            PutExpr(sb, word);
    }

    private static void PutExpr(StringBuilder sb, string expression)
    {
        sb.AppendLine($"    _spineScenePutWord(w, chunkLo, chunkHi, o, {expression}); w += 1u;");
    }

    private static void PutString(StringBuilder sb, SpineSceneCode code, string text)
    {
        foreach (uint word in SpineSceneCode.EncodeString(text))
            PutExpr(sb, $"0x{word:X8}u");
    }

    private static void EmitStart(StringBuilder sb, SpineSceneCode code)
    {
        sb.AppendLine($$"""
            void _spineSceneSaveStart(uint t, uint num, uint scene, uint capacity)
            {
                uint* st = _spineSceneScratch();
                uint* ob = _spineOutbox_{{SpineScene.Outbox}}();
                uint lo = {{code.IndexLower}}(scene), hi = {{code.IndexUpper}}(scene), n = hi - lo;
                uint base = SC_FILE_HEADER_WORDS + n + 1u;
                // Scratch while sizing: offsets at file words 6..6+n, temporary ids after them.
                uint first = SC_SCRATCH_BASE + base + n;
                if (capacity < first)
                {
                    if (t == 0u) _spineSceneNeedScratch(ob, num, scene, first);
                    return;
                }
                uint* data = st + SC_SCRATCH_BASE;
                uint* off = data + SC_FILE_HEADER_WORDS;
                uint* temp = off + n + 1u;
                uint64_t* entries = {{code.IndexEntries}}();
                uint tile = (n + SC_THREADS - 1u) / SC_THREADS;
                uint a = min(t * tile, n), b = min(a + tile, n);
                for (uint i = a; i < b; i++) temp[i] = uint(entries[lo + i] & 0xFFFFFFFFull);
                DeviceMemoryBarrierWithGroupSync();
                uint sum = 0u;
                for (uint i = a; i < b; i++)
                {
                    uint sz = _spineSceneEntityWords(scene, temp, n, temp[i]);
                    off[i] = sz;
                    sum += sz;
                }
                _spineSceneScan[t] = sum;
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u)
                {
                    uint64_t run = 0ull;
                    for (uint u = 0u; u < SC_THREADS; u++) { _spineSceneBase[u] = uint(run); run += uint64_t(_spineSceneScan[u]); }
                    uint64_t total64 = uint64_t(base) + run;
                    bool over = total64 > uint64_t(SC_MAX_FILE_WORDS);
                    _spineSceneTotal = over ? 0xFFFFFFFFu : uint(total64);
                    _spineSceneOver = over ? 1u : 0u;
                }
                DeviceMemoryBarrierWithGroupSync();
                if (_spineSceneOver != 0u)
                {
                    if (t == 0u) _spineSceneError(ob, num, scene, SC_ERR_TOOBIG, _spineSceneTotal, 0u, 0u, 0u);
                    return;
                }
                uint total = _spineSceneTotal;
                // The whole file image lives at data[0..total), with the sorted ids after it for link lookups.
                uint needed = SC_SCRATCH_BASE + total + n;
                if (capacity < needed)
                {
                    if (t == 0u) _spineSceneNeedScratch(ob, num, scene, needed);
                    return;
                }
                uint* ids = data + total;
                for (uint i = a; i < b; i++) ids[i] = temp[i];
                DeviceMemoryBarrierWithGroupSync();
                uint run2 = _spineSceneBase[t];
                for (uint i = a; i < b; i++)
                {
                    uint sz = off[i];
                    off[i] = base + run2;
                    run2 += sz;
                }
                if (t == 0u)
                {
                    off[n] = total;
                    data[0] = SC_FILE_MAGIC;
                    data[1] = SC_FILE_VERSION;
                    data[2] = total;
                    data[3] = n;
                    data[4] = scene;
                    data[5] = base;
                }
                DeviceMemoryBarrierWithGroupSync();
                for (uint i = a; i < b; i++)
                {
                    uint id = ids[i];
                    uint par = _spineTreeRows()[id].parent;
                    uint parentLocal = par == SPINE_NONE ? 0u : _spineSceneLocalIn(ids, n, par);
                    _spineSceneWriteEntity(scene, ids, n, id, i + 1u, parentLocal, _spineTreeRows()[id].index, off[i], 0u, total, data);
                }
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u)
                {
                    st[SC_ST_PHASE] = SC_PHASE_SAVE;
                    st[SC_ST_SAVE_NUM] = num;
                    st[SC_ST_SAVE_SCENE] = scene;
                    st[SC_ST_SAVE_TOTAL] = total;
                    st[SC_ST_SAVE_N] = n;
                    st[SC_ST_SAVE_CURSOR] = 0u;
                    st[SC_ST_SAVE_IDS] = SC_SCRATCH_BASE + total;
                }
            }
            """);
    }

    private static void EmitChunk(StringBuilder sb, SpineSceneCode code)
    {
        int header = SpineScene.ResponseHeaderWords;
        sb.AppendLine($$"""
            void _spineSceneSaveEmit(uint t)
            {
                uint* st = _spineSceneScratch();
                uint* ob = _spineOutbox_{{SpineScene.Outbox}}();
                uint num = st[SC_ST_SAVE_NUM], scene = st[SC_ST_SAVE_SCENE], total = st[SC_ST_SAVE_TOTAL];
                uint n = st[SC_ST_SAVE_N], cursor = st[SC_ST_SAVE_CURSOR];
                uint* data = st + SC_SCRATCH_BASE;
                uint count = min(SC_CHUNK_WORDS, total - cursor);
                for (uint k = t; k < count; k += SC_THREADS)
                    ob[{{header}}u + k] = data[cursor + k];
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u)
                {
                    bool done = cursor + count >= total;
                    _spineSceneResult(ob, num, done ? SC_STATUS_OK : SC_STATUS_MORE, scene, total, cursor, count, n, 0u);
                    st[SC_ST_SAVE_CURSOR] = cursor + count;
                    if (done) st[SC_ST_PHASE] = 0u;
                }
            }
            """);
    }
}
