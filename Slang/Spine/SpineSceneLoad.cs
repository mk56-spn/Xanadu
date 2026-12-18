using System.Collections.Generic;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The load half of the scene step (<see cref="SpineScene"/>): validates a <c>.xscene</c> payload's words, spawns its
/// entities (fresh ids), then records their <c>SceneId</c> (the target scene), saved components and relations by field
/// name and type (missing fields take defaults, changed types are dropped), saved tags, link targets resolved through
/// the local-id map, and tree links (a prefab's roots attached under the requested parent). All of it is recorded into
/// the command stream and plays back after the step, so change events fire as for gameplay.
/// </summary>
internal static class SpineSceneLoad
{
    public static void Emit(StringBuilder sb, SpineSceneCode code)
    {
        string map = $"_spineList_{SpineScene.Step}__map()";
        string offs = $"_spineList_{SpineScene.Step}__offsets()";
        sb.AppendLine("void _spineSceneLoad(uint scene, uint parent, uint* p, uint words)");
        sb.AppendLine("{");
        sb.AppendLine($"    if (words < {SpineScene.FileHeaderWords}u || p[0] != 0x{SpineScene.FileMagic:X8}u || p[1] != {SpineScene.FileVersion}u) return;");
        sb.AppendLine("    uint total = min(p[2], words);");
        sb.AppendLine($"    if (total < {SpineScene.FileHeaderWords}u) return;");
        sb.AppendLine("    uint ec = p[3];");
        sb.AppendLine($"    if (ec > {SpineScene.MaxEntities}u) return;");
        sb.AppendLine("    if (scene == 0u) scene = p[4];");
        sb.AppendLine($"    uint* map = {map};");
        sb.AppendLine($"    uint* offs = {offs};");
        sb.AppendLine("    uint cur = 5u;");
        // Validation and record-offset scan: a malformed file returns before anything is spawned.
        sb.AppendLine("    for (uint _ei = 0u; _ei < ec; _ei++)");
        sb.AppendLine("    {");
        sb.AppendLine("        uint _start = cur;");
        sb.AppendLine("        if (cur + 3u > total) return;");
        sb.AppendLine("        cur += 3u;");
        EmitScanFields(sb, "        ", "        ");
        sb.AppendLine("        offs[_ei] = _start;");
        sb.AppendLine("    }");
        sb.AppendLine("    for (uint _ei = 0u; _ei < ec; _ei++)");
        sb.AppendLine("    {");
        sb.AppendLine("        Entity _sp = _spineSpawn();");
        sb.AppendLine("        map[_ei] = _sp.id;");
        sb.AppendLine("    }");

        // Second pass: record each entity's scene id, components, tags, relations and tree link.
        sb.AppendLine("    for (uint _ei = 0u; _ei < ec; _ei++)");
        sb.AppendLine("    {");
        sb.AppendLine("        cur = offs[_ei];");
        sb.AppendLine("        uint _id = map[_ei];");
        sb.AppendLine("        Entity _owner = entityOf(_id);");
        sb.AppendLine("        uint _parentLocal = p[cur + 1u];");
        sb.AppendLine("        uint _childIndex = p[cur + 2u];");
        sb.AppendLine("        cur += 3u;");
        sb.AppendLine($"        {code.Scene.Name} _sid = {{}};");
        sb.AppendLine($"        _sid.{code.Scene.IndexField} = scene;");
        sb.AppendLine($"        _spineSet_{code.Scene.Name}(_owner, _sid);");
        int block = 0;

        // Components.
        sb.AppendLine("        uint _cn = p[cur++];");
        sb.AppendLine("        for (uint _ci = 0u; _ci < _cn; _ci++)");
        sb.AppendLine("        {");
        sb.AppendLine("            uint _nameAt = cur;");
        sb.AppendLine("            cur = _spineSceneNextName(p, cur);");
        sb.AppendLine("            uint _fc = p[cur++];");
        sb.AppendLine("            bool _done = false;");
        foreach (SceneComponentCode comp in code.Components)
        {
            int b = block++;
            sb.AppendLine($"            if (!_done && {code.StrId(comp.Show)}(p, _nameAt))");
            sb.AppendLine("            {");
            sb.AppendLine("                _done = true;");
            sb.AppendLine($"                {comp.Emitted} _c{b} = {{}};");
            sb.AppendLine($"                for (uint _f{b} = 0u; _f{b} < _fc; _f{b}++)");
            sb.AppendLine("                {");
            sb.AppendLine($"                    uint _fn{b} = cur; cur = _spineSceneNextName(p, cur);");
            sb.AppendLine($"                    uint _ft{b} = cur; cur = _spineSceneNextName(p, cur);");
            sb.AppendLine($"                    uint _wc{b} = p[cur++]; uint _vat{b} = cur; cur += _wc{b};");
            EmitFieldMatches(sb, code, comp.Fields, $"_c{b}", $"_fn{b}", $"_ft{b}", $"_wc{b}", $"_vat{b}", b);
            sb.AppendLine("                }");
            sb.AppendLine($"                _spineSet_{comp.Emitted}(_owner, _c{b});");
            sb.AppendLine("            }");
        }
        EmitSkipFields(sb, block++, "            ", "            ", "_fc");
        sb.AppendLine("        }");

        // Tags.
        sb.AppendLine("        uint _tn = p[cur++];");
        sb.AppendLine("        for (uint _ti = 0u; _ti < _tn; _ti++)");
        sb.AppendLine("        {");
        sb.AppendLine("            uint _nameAt = cur;");
        sb.AppendLine("            cur = _spineSceneNextName(p, cur);");
        foreach (SceneTagCode tag in code.Tags)
            sb.AppendLine($"            if ({code.StrId(tag.Show)}(p, _nameAt)) _spineAddTag(_owner, _spineTagBit_{tag.Emitted});");
        sb.AppendLine("        }");

        // Relations.
        sb.AppendLine("        uint _rn = p[cur++];");
        sb.AppendLine("        for (uint _ri = 0u; _ri < _rn; _ri++)");
        sb.AppendLine("        {");
        sb.AppendLine("            uint _nameAt = cur;");
        sb.AppendLine("            cur = _spineSceneNextName(p, cur);");
        sb.AppendLine("            uint _rfc = p[cur++];");
        sb.AppendLine("            bool _done = false;");
        foreach (SceneRelationCode rel in code.Relations)
        {
            int b = block++;
            sb.AppendLine($"            if (!_done && {code.StrId(rel.Show)}(p, _nameAt))");
            sb.AppendLine("            {");
            sb.AppendLine("                _done = true;");
            sb.AppendLine($"                {rel.Emitted} _rv{b} = {{}};");
            sb.AppendLine($"                for (uint _rf{b} = 0u; _rf{b} < _rfc; _rf{b}++)");
            sb.AppendLine("                {");
            sb.AppendLine($"                    uint _fn{b} = cur; cur = _spineSceneNextName(p, cur);");
            sb.AppendLine($"                    uint _ft{b} = cur; cur = _spineSceneNextName(p, cur);");
            sb.AppendLine($"                    uint _wc{b} = p[cur++]; uint _vat{b} = cur; cur += _wc{b};");
            EmitFieldMatches(sb, code, rel.Fields, $"_rv{b}", $"_fn{b}", $"_ft{b}", $"_wc{b}", $"_vat{b}", b);
            sb.AppendLine("                }");
            if (rel.Link)
                sb.AppendLine($"                if (_rv{b}.{rel.Key}.id != SPINE_NONE && _rv{b}.{rel.Key}.id != 0u) _spineSet_{rel.Emitted}(_owner, _rv{b});");
            else
                sb.AppendLine($"                _spineSet_{rel.Emitted}(_owner, _rv{b});");
            sb.AppendLine("            }");
        }
        EmitSkipFields(sb, block++, "            ", "            ", "_rfc");
        sb.AppendLine("        }");

        // Tree: a child under its saved local parent, else a prefab's root under the requested parent.
        sb.AppendLine("        if (_parentLocal != 0u && _parentLocal <= ec)");
        sb.AppendLine("            _spineTreeInsert(_id, map[_parentLocal - 1u], _childIndex);");
        sb.AppendLine("        else if (parent != 0u && parent < SPINE_ENTITIES)");
        sb.AppendLine("            _spineTreeAdopt(_id, parent);");
        sb.AppendLine("    }");
        sb.AppendLine("}");
    }

    private static void EmitFieldMatches(StringBuilder sb, SpineSceneCode code, IReadOnlyList<SceneFieldCode> fields, string target,
        string fn, string ft, string wc, string vat, int block)
    {
        var seen = new HashSet<string>();
        foreach (SceneFieldCode field in fields)
        {
            if (!seen.Add(field.Name))
                continue;
            string words = SpineSavedFields.Words(field.Type).ToString();
            string expr = SpineSceneCode.ReadField(field.Type, "p", vat, id => $"_spineSceneResolve(map, ec, {id})");
            sb.AppendLine($"                    if ({code.StrId(field.Name)}(p, {fn}) && {code.StrId(field.Type)}(p, {ft}) && {wc} == {words}u) {target}.{field.Name} = {expr};");
        }
    }

    private static void EmitSkipFields(StringBuilder sb, int block, string outer, string _, string countVar)
    {
        sb.AppendLine($"{outer}if (!_done)");
        sb.AppendLine($"{outer}{{");
        sb.AppendLine($"{outer}    for (uint _sf{block} = 0u; _sf{block} < {countVar}; _sf{block}++)");
        sb.AppendLine($"{outer}    {{");
        sb.AppendLine($"{outer}        cur = _spineSceneNextName(p, cur);");
        sb.AppendLine($"{outer}        cur = _spineSceneNextName(p, cur);");
        sb.AppendLine($"{outer}        uint _sw{block} = p[cur++]; cur += _sw{block};");
        sb.AppendLine($"{outer}    }}");
        sb.AppendLine($"{outer}}}");
    }

    /// <summary>The bounds-checked skip over one entity record (components, tags and relations) in the validation pass.</summary>
    private static void EmitScanFields(StringBuilder sb, string outer, string _)
    {
        sb.AppendLine($"{outer}if (cur >= total) return;");
        sb.AppendLine($"{outer}uint _vcn = p[cur++];");
        EmitScanList(sb, outer, "_vcn", "_vci", "_vfc", "_vfi");
        sb.AppendLine($"{outer}if (cur >= total) return;");
        sb.AppendLine($"{outer}uint _vtn = p[cur++];");
        sb.AppendLine($"{outer}for (uint _vti = 0u; _vti < _vtn; _vti++) {{ cur = _spineSceneSkipName(p, cur, total); if (cur > total) return; }}");
        sb.AppendLine($"{outer}if (cur >= total) return;");
        sb.AppendLine($"{outer}uint _vrn = p[cur++];");
        EmitScanList(sb, outer, "_vrn", "_vri", "_vrfc", "_vrfi");
    }

    private static void EmitScanList(StringBuilder sb, string outer, string count, string index, string fields, string fieldIndex)
    {
        sb.AppendLine($"{outer}for (uint {index} = 0u; {index} < {count}; {index}++)");
        sb.AppendLine($"{outer}{{");
        sb.AppendLine($"{outer}    cur = _spineSceneSkipName(p, cur, total);");
        sb.AppendLine($"{outer}    if (cur >= total) return;");
        sb.AppendLine($"{outer}    uint {fields} = p[cur++];");
        sb.AppendLine($"{outer}    for (uint {fieldIndex} = 0u; {fieldIndex} < {fields}; {fieldIndex}++)");
        sb.AppendLine($"{outer}    {{");
        sb.AppendLine($"{outer}        cur = _spineSceneSkipName(p, cur, total);");
        sb.AppendLine($"{outer}        cur = _spineSceneSkipName(p, cur, total);");
        sb.AppendLine($"{outer}        if (cur >= total) return;");
        sb.AppendLine($"{outer}        uint _wc{fieldIndex} = p[cur++];");
        sb.AppendLine($"{outer}        if (_wc{fieldIndex} > total - cur) return;");
        sb.AppendLine($"{outer}        cur += _wc{fieldIndex};");
        sb.AppendLine($"{outer}    }}");
        sb.AppendLine($"{outer}}}");
    }
}
