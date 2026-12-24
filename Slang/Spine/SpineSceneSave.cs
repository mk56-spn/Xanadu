using System.Collections.Generic;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The save half of the scene step (<see cref="SpineScene"/>): starting a save finds the scene's entities among the
/// world's ids and numbers them in id order, computes every record's word count and the offset table's prefix sums in
/// parallel (one workgroup of 1024), then writes every record into the file image in the same frame. A scene's entities
/// are those wearing its id, and those of another scene that hang below one of them (a nested scene), which keep their
/// own id in the file. The captured image lives in scratch (not part of a snapshot), and later frames stream it one
/// chunk a frame into the outbox, so structural changes to the scene while streaming never reach the file: it is one
/// frame's picture of the scene. A seek request makes it write a missed chunk again.
/// </summary>
internal static class SpineSceneSave
{
    public static void Emit(StringBuilder sb, SpineSceneCode code)
    {
        sb.AppendLine("groupshared uint _spineSceneScan[1024];");
        sb.AppendLine("groupshared uint _spineSceneBase[1024];");
        sb.AppendLine("groupshared uint _spineSceneTotal;");
        sb.AppendLine("groupshared uint _spineSceneOver;");
        EmitMember(sb, code);
        EmitEntityWords(sb, code);
        EmitWriteEntity(sb, code);
        EmitStart(sb);
        EmitChunk(sb);
    }

    /// <summary>The record's word count: the fixed header, each present saved component, tag and in-scene relation row.</summary>
    private static void EmitEntityWords(StringBuilder sb, SpineSceneCode code)
    {
        sb.AppendLine("uint _spineSceneEntityWords(uint* locals, uint ids, uint id)");
        sb.AppendLine("{");
        sb.AppendLine("    uint w = 4u;");
        sb.AppendLine("    w += 1u;");
        foreach (SceneComponentCode comp in code.Components)
            sb.AppendLine($"    if (_spineHas_{comp.Emitted}(id)) w += {RowWords(comp.Show, comp.Fields)};");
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
                sb.AppendLine($"            if (_spineSceneLocalOf(locals, ids, _rv.{rel.Key}) == 0u) continue;");
            sb.AppendLine($"            w += {RowWords(rel.Show, rel.Fields)};");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
        }
        sb.AppendLine("    return w;");
        sb.AppendLine("}");
    }

    /// <summary>The Slang counting a saved row's words: its name, its field count and each leaf's name, type, word count and words.</summary>
    private static string RowWords(string show, IReadOnlyList<SavedLeaf> leaves)
    {
        int words = SpineSceneCode.EncodedWords(show) + 1;
        string arrays = "";
        foreach (SavedLeaf leaf in leaves)
        {
            words += SpineSceneCode.EncodedWords(leaf.Name) + SpineSceneCode.EncodedWords(leaf.Type) + 1;
            if (leaf.Length is null)
                words += SpineSavedTypes.Words(leaf.Type);
            else
                arrays += $" + {SpineSceneCode.Elements(leaf)} * {SpineSavedTypes.Words(leaf.Type)}u";
        }
        return $"{words}u{arrays}";
    }

    /// <summary>One entity's whole record, from word <c>w</c> of the file image <c>o</c>.</summary>
    private static void EmitWriteEntity(StringBuilder sb, SpineSceneCode code)
    {
        sb.AppendLine("void _spineSceneWriteEntity(uint* locals, uint ids, uint id, uint local, uint parentLocal, uint childIndex, uint nested, uint w, uint* o)");
        sb.AppendLine("{");
        PutExpr(sb, "local");
        PutExpr(sb, "parentLocal");
        PutExpr(sb, "childIndex");
        PutExpr(sb, "nested");
        sb.AppendLine("    uint _cn = 0u;");
        foreach (SceneComponentCode comp in code.Components)
            sb.AppendLine($"    if (_spineHas_{comp.Emitted}(id)) _cn++;");
        PutExpr(sb, "_cn");
        foreach (SceneComponentCode comp in code.Components)
        {
            sb.AppendLine($"    if (_spineHas_{comp.Emitted}(id))");
            sb.AppendLine("    {");
            sb.AppendLine($"        {comp.Emitted} _c = *_spineAt_{comp.Emitted}(id);");
            PutString(sb, comp.Show);
            PutExpr(sb, $"{comp.Fields.Count}u");
            foreach (SavedLeaf field in comp.Fields)
                EmitField(sb, field, $"_c.{field.Access}");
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
            PutString(sb, tag.Show);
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
                sb.AppendLine($"            if (_spineSceneLocalOf(locals, ids, _rv.{rel.Key}) == 0u) continue;");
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
                sb.AppendLine($"            if (_spineSceneLocalOf(locals, ids, _rv.{rel.Key}) == 0u) continue;");
            PutString(sb, rel.Show);
            PutExpr(sb, $"{rel.Fields.Count}u");
            foreach (SavedLeaf field in rel.Fields)
                EmitField(sb, field, $"_rv.{field.Access}");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
        }
        sb.AppendLine("}");
    }

    private static void EmitField(StringBuilder sb, SavedLeaf leaf, string access)
    {
        PutString(sb, leaf.Name);
        PutString(sb, leaf.Type);
        PutExpr(sb, $"{SpineSceneCode.Elements(leaf)} * {SpineSavedTypes.Words(leaf.Type)}u");
        if (leaf.Length is not null)
            sb.AppendLine($"    for (uint {SpineSavedFields.Element} = 0u; {SpineSavedFields.Element} < {SpineSceneCode.Elements(leaf)}; {SpineSavedFields.Element}++) {{");
        foreach (string word in SpineSceneCode.WordExprs(leaf, access, entity => $"_spineSceneLocalOf(locals, ids, {entity})"))
            PutExpr(sb, word);
        if (leaf.Length is not null)
            sb.AppendLine("    }");
    }

    private static void PutExpr(StringBuilder sb, string expression)
    {
        sb.AppendLine($"    o[w] = {expression}; w += 1u;");
    }

    private static void PutString(StringBuilder sb, string text)
    {
        foreach (uint word in SpineSceneCode.EncodeString(text))
            PutExpr(sb, $"0x{word:X8}u");
    }

    private static void EmitMember(StringBuilder sb, SpineSceneCode code)
    {
        string scene = code.Scene.Name, field = code.Scene.IndexField!;
        sb.AppendLine($$"""
            /// The scene `id` wears; 0 when none.
            uint _spineSceneOf(uint id) { return _spineAlive(id) && _spineHas_{{scene}}(id) ? _spineAt_{{scene}}(id)->{{field}} : 0u; }
            /// Whether a save of `scene` keeps `id`: it is in the scene, or in another one nested below an entity of it.
            bool _spineSceneKeeps(uint scene, uint id)
            {
                uint own = _spineSceneOf(id);
                if (own == 0u || own == scene) return own == scene && own != 0u;
                for (uint up = _spineTreeRows()[id].parent; up != SPINE_NONE; up = _spineTreeRows()[up].parent)
                    if (_spineSceneOf(up) == scene) return true;
                return false;
            }
            /// The local id (1..n) of `e` in a save's table of `ids` locals; 0 when the save doesn't keep it.
            uint _spineSceneLocalOf(uint* locals, uint ids, Entity e) { return e.id < ids && _spineLive(e) ? locals[e.id] : 0u; }
            /// Exclusive prefix sums of each thread's `mine` into _spineSceneBase, and their sum.
            uint64_t _spineScenePrefix()
            {
                uint64_t run = 0ull;
                for (uint u = 0u; u < SC_THREADS; u++) { _spineSceneBase[u] = uint(run); run += uint64_t(_spineSceneScan[u]); }
                return run;
            }
            """);
    }

    private static void EmitStart(StringBuilder sb)
    {
        sb.AppendLine($$"""
            void _spineSceneSaveStart(uint t, uint num, uint scene, uint capacity)
            {
                uint* st = _spineSceneScratch();
                uint* ob = _spineOutbox_{{SpineScene.Outbox}}();
                // Scratch: the file image from SC_SCRATCH_BASE, and at the capacity's end each id's local id, then each local's id before it.
                uint ids = min(_spineWorld()->sequenceId, SPINE_ENTITIES);
                uint first = SC_SCRATCH_BASE + SC_FILE_HEADER_WORDS + 1u + 3u * ids;
                if (capacity < first)
                {
                    if (t == 0u) _spineSceneNeedScratch(ob, num, scene, first);
                    return;
                }
                uint* data = st + SC_SCRATCH_BASE;
                uint* locals = st + (capacity - ids);
                uint idTile = (ids + SC_THREADS - 1u) / SC_THREADS;
                uint idA = min(t * idTile, ids), idB = min(idA + idTile, ids), kept = 0u;
                for (uint id = idA; id < idB; id++)
                {
                    uint keep = _spineSceneKeeps(scene, id) ? 1u : 0u;
                    locals[id] = keep;
                    kept += keep;
                }
                _spineSceneScan[t] = kept;
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u) _spineSceneTotal = uint(_spineScenePrefix());
                DeviceMemoryBarrierWithGroupSync();
                uint n = _spineSceneTotal;
                uint* who = st + (capacity - ids - n);
                uint next = _spineSceneBase[t];
                for (uint id = idA; id < idB; id++)
                {
                    if (locals[id] == 0u) continue;
                    who[next] = id;
                    locals[id] = ++next;
                }
                DeviceMemoryBarrierWithGroupSync();
                uint base = SC_FILE_HEADER_WORDS + n + 1u;
                uint* off = data + SC_FILE_HEADER_WORDS;
                uint tile = (n + SC_THREADS - 1u) / SC_THREADS;
                uint a = min(t * tile, n), b = min(a + tile, n), sum = 0u;
                for (uint i = a; i < b; i++)
                {
                    uint sz = _spineSceneEntityWords(locals, ids, who[i]);
                    off[i] = sz;
                    sum += sz;
                }
                _spineSceneScan[t] = sum;
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u)
                {
                    uint64_t total64 = uint64_t(base) + _spineScenePrefix();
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
                uint needed = SC_SCRATCH_BASE + total + n + ids;
                if (capacity < needed)
                {
                    if (t == 0u) _spineSceneNeedScratch(ob, num, scene, needed);
                    return;
                }
                uint run = base + _spineSceneBase[t];
                for (uint i = a; i < b; i++)
                {
                    uint id = who[i], sz = off[i], own = _spineSceneOf(id);
                    off[i] = run;
                    // Its parent in the file is its nearest ancestor the file keeps, its place there the branch's it hangs on.
                    uint via = id, up = _spineTreeRows()[id].parent;
                    while (up != SPINE_NONE && locals[up] == 0u) { via = up; up = _spineTreeRows()[up].parent; }
                    uint parentLocal = up == SPINE_NONE ? 0u : locals[up];
                    _spineSceneWriteEntity(locals, ids, id, i + 1u, parentLocal, _spineTreeRows()[up == SPINE_NONE ? id : via].index, own == scene ? 0u : own, run, data);
                    run += sz;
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
                    data[6] = 0u; // the game's version: the host writes it in the file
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
                }
            }
            """);
    }

    private static void EmitChunk(StringBuilder sb)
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
