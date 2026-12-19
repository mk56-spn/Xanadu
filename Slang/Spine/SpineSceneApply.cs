using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The spawn and apply batches of a validated scene load (<see cref="SpineScene"/>): fresh entities are spawned first in
/// batches bounded by the world's command cap, then linked into their tree (<see cref="SpineSceneLink"/>), then each
/// entity's <c>SceneId</c>, saved components, tags and relations are recorded in batches bounded by the command and value caps. Batches run once a frame, so a large scene
/// loads over several frames without passing a cap; a small one finishes in the frame its file completes.
/// </summary>
internal static class SpineSceneApply
{
    public static void Emit(StringBuilder sb, SpineSceneCode code)
    {
        sb.AppendLine($$"""
            /// Records a create for an id claimed by the scene loader (from the free stack or the sequence).
            Entity _spineSceneCreate(uint id)
            {
                if (id >= SPINE_ENTITIES) { _spineFail(SPINE_ERR_IDS, id + 1u); return ENTITY_NONE; }
                _spineRecord(id, SPINE_OP_CREATE, 0u, SPINE_NONE);
                Entity e = { id, _spineNodes()[id].rev };
                return e;
            }
            void _spineSceneSpawnBatch(uint t)
            {
                uint* st = _spineSceneScratch();
                if (st[SC_ST_PHASE] != SC_PHASE_SPAWN) return;
                uint ec = st[SC_ST_EC], cur = st[SC_ST_SPAWN];
                uint batch = min(ec - cur, max(16u, SPINE_CMDS / 4u));
                uint* map = (uint*)(st + st[SC_ST_MAP]);
                if (t == 0u)
                {
                    uint top = _spineWorld()->freeTop;
                    if (top > SPINE_ENTITIES) top = 0u;
                    uint freeTake = min(top, batch), seqTake = batch - freeTake;
                    uint seq = _spineWorld()->sequenceId;
                    if (seqTake > 0u && uint64_t(seq) + uint64_t(seqTake) > uint64_t(SPINE_ENTITIES))
                        _spineFail(SPINE_ERR_IDS, uint(min(uint64_t(seq) + uint64_t(seqTake), 0xFFFFFFFFull)));
                    uint* freeIds = _spineFreeIds();
                    for (uint k = 0u; k < batch; k++)
                        map[cur + k] = k < freeTake ? freeIds[top - 1u - k] : seq + (k - freeTake);
                    if (freeTake > 0u) _spineWorld()->freeTop = top - freeTake;
                    if (seqTake > 0u) _spineWorld()->sequenceId = seq + seqTake;
                }
                DeviceMemoryBarrierWithGroupSync();
                for (uint k = t; k < batch; k += SC_THREADS)
                {
                    uint i = cur + k;
                    Entity e = _spineSceneCreate(map[i]);
                    map[i] = e.id;
                }
                if (t == 0u)
                {
                    st[SC_ST_SPAWN] = cur + batch;
                    if (st[SC_ST_SPAWN] >= ec)
                    {
                        st[SC_ST_LINK] = 0u;
                        st[SC_ST_LINKREADY] = 0u;
                        st[SC_ST_PHASE] = SC_PHASE_LINK;
                    }
                }
            }
            """);
        EmitApply(sb, code);
    }

    private static void EmitApply(StringBuilder sb, SpineSceneCode code)
    {
        // A frame may finish the spawns (a quarter of the commands) and the links (a quarter) and start applying: the rest is this batch's.
        int commands = 2 * (4 + code.Components.Count + code.Tags.Count);
        string valueBytes = string.Concat(code.Components.Select(c => $" + {SpineAbi.SizeOf(c.Emitted)} + 16u"))
            + string.Concat(code.Relations.Select(r => $" + {SpineAbi.SizeOf(r.Emitted)} + 16u"));
        string batch = $"min(ec - cur, min(max(16u, SPINE_CMDS / {commands}u), max(16u, SPINE_VALUE_BYTES / (2u * (24u{valueBytes})))))";
        sb.AppendLine($$"""
            void _spineSceneApplyBatch(uint t)
            {
                uint* st = _spineSceneScratch();
                uint* ob = _spineOutbox_{{SpineScene.Outbox}}();
                if (st[SC_ST_PHASE] != SC_PHASE_APPLY) return;
                uint* p = st + SC_SCRATCH_BASE;
                uint ec = st[SC_ST_EC], cur = st[SC_ST_APPLY];
                uint batch = {{batch}};
                uint* map = (uint*)(st + st[SC_ST_MAP]);
                uint eff = st[SC_ST_EFFECTIVE];
                for (uint k = t; k < batch; k += SC_THREADS)
                {
                    uint i = cur + k;
                    uint at = p[SC_FILE_HEADER_WORDS + i];
                    at += 3u;
                    uint nested = p[at++];
                    uint id = map[i];
                    Entity owner = entityOf(id);
                    {{code.Scene.Name}} _sid = {};
                    _sid.{{code.Scene.IndexField}} = nested != 0u ? nested : eff;
                    _spineSet_{{code.Scene.Name}}(owner, _sid);
            """);
        EmitComponents(sb, code);
        EmitTags(sb, code);
        EmitRelations(sb, code);
        sb.AppendLine("""
                }
                if (t == 0u)
                {
                    uint done = cur + batch;
                    st[SC_ST_APPLY] = done;
                    if (done >= ec)
                    {
                        _spineSceneResult(ob, st[SC_ST_NUM], SC_STATUS_OK, eff, ec, 0u, 0u, 0u, 0u);
                        st[SC_ST_PHASE] = 0u;
                    }
                }
            }
            """);
    }

    private static void EmitComponents(StringBuilder sb, SpineSceneCode code)
    {
        sb.AppendLine("                uint _cn = p[at++];");
        sb.AppendLine("                for (uint _ci = 0u; _ci < _cn; _ci++)");
        sb.AppendLine("                {");
        sb.AppendLine("                    uint _nameAt = at; at = _spineSceneNextName(p, at);");
        sb.AppendLine("                    uint _fc = p[at++];");
        sb.AppendLine("                    bool _done = false;");
        int b = 0;
        foreach (SceneComponentCode comp in code.Components)
        {
            string v = $"_c{b++}";
            sb.AppendLine($"                    if (!_done && {code.StrId(comp.Show)}(p, _nameAt))");
            sb.AppendLine("                    {");
            sb.AppendLine("                        _done = true;");
            sb.AppendLine($"                        {comp.Emitted} {v} = {{}};");
            sb.AppendLine($"                        for (uint _f{b} = 0u; _f{b} < _fc; _f{b}++)");
            sb.AppendLine("                        {");
            sb.AppendLine($"                            uint _fn{b} = at; at = _spineSceneNextName(p, at);");
            sb.AppendLine($"                            uint _ft{b} = at; at = _spineSceneNextName(p, at);");
            sb.AppendLine($"                            uint _wc{b} = p[at++]; uint _va{b} = at; at += _wc{b};");
            EmitFieldMatches(sb, code, comp.Fields, v, $"_fn{b}", $"_ft{b}", $"_wc{b}", $"_va{b}");
            sb.AppendLine("                        }");
            sb.AppendLine($"                        _spineSet_{comp.Emitted}(owner, {v});");
            sb.AppendLine("                    }");
        }
        sb.AppendLine("                    if (!_done)");
        sb.AppendLine("                    {");
        sb.AppendLine("                        for (uint _sf = 0u; _sf < _fc; _sf++)");
        sb.AppendLine("                        {");
        sb.AppendLine("                            at = _spineSceneNextName(p, at);");
        sb.AppendLine("                            at = _spineSceneNextName(p, at);");
        sb.AppendLine("                            uint _sw = p[at++]; at += _sw;");
        sb.AppendLine("                        }");
        sb.AppendLine("                    }");
        sb.AppendLine("                }");
    }

    private static void EmitTags(StringBuilder sb, SpineSceneCode code)
    {
        sb.AppendLine("                uint _tn = p[at++];");
        sb.AppendLine("                for (uint _ti = 0u; _ti < _tn; _ti++)");
        sb.AppendLine("                {");
        sb.AppendLine("                    uint _nameAt = at; at = _spineSceneNextName(p, at);");
        foreach (SceneTagCode tag in code.Tags)
            sb.AppendLine($"                    if ({code.StrId(tag.Show)}(p, _nameAt)) _spineAddTag(owner, _spineTagBit_{tag.Emitted});");
        sb.AppendLine("                }");
    }

    private static void EmitRelations(StringBuilder sb, SpineSceneCode code)
    {
        sb.AppendLine("                uint _rn = p[at++];");
        sb.AppendLine("                for (uint _ri = 0u; _ri < _rn; _ri++)");
        sb.AppendLine("                {");
        sb.AppendLine("                    uint _nameAt = at; at = _spineSceneNextName(p, at);");
        sb.AppendLine("                    uint _rfc = p[at++];");
        sb.AppendLine("                    bool _done = false;");
        int b = 0;
        foreach (SceneRelationCode rel in code.Relations)
        {
            string v = $"_rv{b++}";
            sb.AppendLine($"                    if (!_done && {code.StrId(rel.Show)}(p, _nameAt))");
            sb.AppendLine("                    {");
            sb.AppendLine("                        _done = true;");
            sb.AppendLine($"                        {rel.Emitted} {v} = {{}};");
            sb.AppendLine($"                        for (uint _f{b} = 0u; _f{b} < _rfc; _f{b}++)");
            sb.AppendLine("                        {");
            sb.AppendLine($"                            uint _fn{b} = at; at = _spineSceneNextName(p, at);");
            sb.AppendLine($"                            uint _ft{b} = at; at = _spineSceneNextName(p, at);");
            sb.AppendLine($"                            uint _wc{b} = p[at++]; uint _va{b} = at; at += _wc{b};");
            EmitFieldMatches(sb, code, rel.Fields, v, $"_fn{b}", $"_ft{b}", $"_wc{b}", $"_va{b}");
            sb.AppendLine("                        }");
            if (rel.Link)
                sb.AppendLine($"                        if ({v}.{rel.Key}.id != SPINE_NONE && {v}.{rel.Key}.id != 0u) _spineSet_{rel.Emitted}(owner, {v});");
            else
                sb.AppendLine($"                        _spineSet_{rel.Emitted}(owner, {v});");
            sb.AppendLine("                    }");
        }
        sb.AppendLine("                    if (!_done)");
        sb.AppendLine("                    {");
        sb.AppendLine("                        for (uint _sf = 0u; _sf < _rfc; _sf++)");
        sb.AppendLine("                        {");
        sb.AppendLine("                            at = _spineSceneNextName(p, at);");
        sb.AppendLine("                            at = _spineSceneNextName(p, at);");
        sb.AppendLine("                            uint _sw = p[at++]; at += _sw;");
        sb.AppendLine("                        }");
        sb.AppendLine("                    }");
        sb.AppendLine("                }");
    }

    private static void EmitFieldMatches(StringBuilder sb, SpineSceneCode code, IReadOnlyList<SavedLeaf> leaves, string target,
        string fn, string ft, string wc, string vat)
    {
        foreach (SavedLeaf leaf in leaves)
        {
            int words = SpineSavedTypes.Words(leaf.Type);
            const string el = SpineSavedFields.Element;
            string at = leaf.Length is null ? vat : $"{vat} + {el} * {words}u";
            string expr = SpineSceneCode.ReadField(leaf, "p", at, id => $"_spineSceneResolve(map, ec, {id})");
            string each = leaf.Length is null ? "" : $"for (uint {el} = 0u; {el} < min({wc} / {words}u, {SpineSceneCode.Elements(leaf)}); {el}++) ";
            sb.AppendLine($"                            if ({code.StrId(leaf.Name)}(p, {fn}) && {code.StrId(leaf.Type)}(p, {ft})) {each}{target}.{leaf.Access} = {expr};");
        }
    }
}
