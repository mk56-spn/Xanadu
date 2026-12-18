using System.Collections.Generic;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The save half of the scene step (<see cref="SpineScene"/>): serialises one scene's entities, in the scene index's
/// order (entity id ascending), into the <c>.xscene</c> format (<see cref="Serialisation.Scenes.SceneBinary"/>). Every
/// request asks for the chunk at a file word offset; it computes every entity record's word count and the offset table
/// in parallel (one workgroup of 1024, tile prefix sums), then writes the chunk's words in parallel (the header and
/// offset table by word, each entity's record by one thread). Nothing is stored between requests, so a held world can
/// answer the same chunk again, and a file of any size streams in <see cref="SpineScene.ChunkWords"/>-word chunks.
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
        EmitSaveChunk(sb, code);
    }

    /// <summary>The record's word count: the fixed header, each present saved component, tag and in-scene relation row.</summary>
    private static void EmitEntityWords(StringBuilder sb, SpineSceneCode code)
    {
        sb.AppendLine("uint _spineSceneEntityWords(uint scene, uint lo, uint hi, uint id)");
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
                sb.AppendLine($"            if (_spineSceneLocalIn(lo, hi, _rv.{rel.Key}.id) == 0u) continue;");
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
        sb.AppendLine("void _spineSceneWriteEntity(uint scene, uint lo, uint hi, uint id, uint local, uint parentLocal, uint childIndex, uint w, uint chunkLo, uint chunkHi, uint* o)");
        sb.AppendLine("{");
        PutExpr(sb, "local");
        PutExpr(sb, "parentLocal");
        PutExpr(sb, "childIndex");
        // Components: count the present saved ones, then each.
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
        // Tags.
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
        // Relations: count the rows whose link target is in the scene, then write them.
        sb.AppendLine("    uint _rn = 0u;");
        foreach (SceneRelationCode rel in code.Relations)
        {
            sb.AppendLine("    {");
            sb.AppendLine($"        {SpineRelations.Range(rel.Emitted)} _rg = _spineRelations_{rel.Emitted}(id);");
            sb.AppendLine("        for (uint _k = 0u; _k < _rg.count; _k++)");
            sb.AppendLine("        {");
            sb.AppendLine($"            {rel.Emitted} _rv = _rg[_k];");
            if (rel.Link)
                sb.AppendLine($"            if (_spineSceneLocalIn(lo, hi, _rv.{rel.Key}.id) == 0u) continue;");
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
                sb.AppendLine($"            if (_spineSceneLocalIn(lo, hi, _rv.{rel.Key}.id) == 0u) continue;");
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
        foreach (string word in SpineSceneCode.WordExprs(field.Type, access, id => $"_spineSceneLocalIn(lo, hi, {id})"))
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

    private static void EmitSaveChunk(StringBuilder sb, SpineSceneCode code)
    {
        int header = SpineScene.ResponseHeaderWords;
        sb.AppendLine($$"""
            void _spineSceneSaveChunk(uint t, uint num, uint scene, uint wordOffset, uint capacity)
            {
                uint* st = _spineSceneScratch();
                uint* ob = _spineOutbox_{{SpineScene.Outbox}}();
                if (st[SC_ST_PHASE] != 0u)
                {
                    if (t == 0u) _spineSceneError(ob, num, scene, SC_ERR_BUSY, 0u, 0u, 0u, 0u);
                    return;
                }
                uint lo = {{code.IndexLower}}(scene), hi = {{code.IndexUpper}}(scene), n = hi - lo;
                uint base = SC_FILE_HEADER_WORDS + n + 1u;
                uint needed = SC_SCRATCH_BASE + n + 1u;
                if (capacity < needed)
                {
                    if (t == 0u) _spineSceneNeedScratch(ob, num, scene, needed);
                    return;
                }
                uint* off = st + SC_SCRATCH_BASE;
                uint64_t* entries = {{code.IndexEntries}}();
                uint tile = (n + SC_THREADS - 1u) / SC_THREADS;
                uint a = min(t * tile, n), b = min(a + tile, n);
                uint sum = 0u;
                for (uint i = a; i < b; i++)
                {
                    uint id = uint(entries[lo + i] & 0xFFFFFFFFull);
                    uint sz = _spineSceneEntityWords(scene, lo, hi, id);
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
                uint run2 = _spineSceneBase[t];
                for (uint i = a; i < b; i++)
                {
                    uint sz = off[i];
                    off[i] = base + run2;
                    run2 += sz;
                }
                if (t == 0u) off[n] = _spineSceneTotal;
                DeviceMemoryBarrierWithGroupSync();
                uint total = _spineSceneTotal;
                if (wordOffset >= total)
                {
                    if (t == 0u) _spineSceneError(ob, num, scene, SC_ERR_BADOFFSET, wordOffset, total, 0u, 0u);
                    return;
                }
                uint count = min(SC_CHUNK_WORDS, total - wordOffset);
                uint chunkEnd = wordOffset + count;
                uint tableHi = min(chunkEnd, base);
                for (uint p = wordOffset + t; p < tableHi; p += SC_THREADS)
                {
                    uint v = 0u;
                    if (p == 0u) v = SC_FILE_MAGIC;
                    else if (p == 1u) v = SC_FILE_VERSION;
                    else if (p == 2u) v = total;
                    else if (p == 3u) v = n;
                    else if (p == 4u) v = scene;
                    else if (p == 5u) v = base;
                    else v = off[p - SC_FILE_HEADER_WORDS];
                    ob[{{header}}u + p - wordOffset] = v;
                }
                if (chunkEnd > base && n > 0u)
                {
                    uint first = _spineSceneFindEntity(off, n, max(wordOffset, base));
                    uint last = _spineSceneFindEntity(off, n, chunkEnd - 1u);
                    for (uint e = first + t; e <= last; e += SC_THREADS)
                    {
                        uint id = uint(entries[lo + e] & 0xFFFFFFFFull);
                        uint par = _spineTreeRows()[id].parent;
                        uint parentLocal = par == SPINE_NONE ? 0u : _spineSceneLocalIn(lo, hi, par);
                        _spineSceneWriteEntity(scene, lo, hi, id, e + 1u, parentLocal, _spineTreeRows()[id].index, off[e], wordOffset, chunkEnd, ob + {{header}}u);
                    }
                }
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u)
                    _spineSceneReply(ob, num, chunkEnd >= total ? SC_STATUS_OK : SC_STATUS_MORE, scene, total, wordOffset, count, n, 0u);
            }
            """);
    }
}
