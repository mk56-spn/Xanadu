using System;
using System.Collections.Generic;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The save half of the scene step (<see cref="SpineScene"/>): serialises one scene's entities, in the scene index's
/// order (entity id ascending), into the <c>.xscene</c> format (<see cref="Serialisation.Scenes.SceneBinary"/>):
/// header, then each entity's local id and tree parent/sibling index, its <c>[Saved]</c> components and relations by
/// field name, type and value, its <c>[Saved]</c> tags, and link targets as local ids (0 outside the scene). Runs on one
/// thread; overflow of the outbox fails the save (status 0) rather than writing a short file.
/// </summary>
internal static class SpineSceneSave
{
    public static void Emit(StringBuilder sb, SpineSceneCode code)
    {
        sb.AppendLine("bool _spineSceneSave(uint* o, uint cap, uint scene)");
        sb.AppendLine("{");
        sb.AppendLine("    uint at = 0u;");
        sb.AppendLine($"    uint _n = {code.IndexCount}(scene);");
        sb.AppendLine($"    if (_n > {SpineScene.MaxEntities}u) return false;");
        Put(sb, $"0x{SpineScene.FileMagic:X8}u");
        Put(sb, $"{SpineScene.FileVersion}u");
        Put(sb, "0u"); // total words, filled at the end
        Put(sb, "_n");
        Put(sb, "scene");
        sb.AppendLine("    for (uint _i = 0u; _i < _n; _i++)");
        sb.AppendLine("    {");
        sb.AppendLine($"        Entity _e = {code.IndexEntity}(scene, _i);");
        sb.AppendLine("        if (_e.id == SPINE_NONE) return false;");
        sb.AppendLine("        uint _id = _e.id;");
        Put(sb, "_i + 1u");
        sb.AppendLine("        uint _par = _spineTreeRows()[_id].parent;");
        Put(sb, "_par == SPINE_NONE ? 0u : _spineSceneLocal(scene, _par, _n)");
        Put(sb, "_spineTreeRows()[_id].index");

        // Components: count the saved ones present, then write each.
        sb.AppendLine("        uint _cn = 0u;");
        foreach (SceneComponentCode comp in code.Components)
            sb.AppendLine($"        if (_spineHas_{comp.Emitted}(_id)) _cn++;");
        Put(sb, "_cn");
        foreach (SceneComponentCode comp in code.Components)
        {
            sb.AppendLine($"        if (_spineHas_{comp.Emitted}(_id))");
            sb.AppendLine("        {");
            sb.AppendLine($"            {comp.Emitted} _c = *_spineAt_{comp.Emitted}(_id);");
            PutString(sb, code, comp.Show);
            Put(sb, $"{comp.Fields.Count}u");
            foreach (SceneFieldCode field in comp.Fields)
                EmitField(sb, code, field, $"_c.{field.Name}", "_n");
            sb.AppendLine("        }");
        }

        // Tags.
        sb.AppendLine("        uint _tn = 0u;");
        foreach (SceneTagCode tag in code.Tags)
            sb.AppendLine($"        if (_spineHas_{tag.Emitted}(_id)) _tn++;");
        Put(sb, "_tn");
        foreach (SceneTagCode tag in code.Tags)
        {
            sb.AppendLine($"        if (_spineHas_{tag.Emitted}(_id))");
            sb.AppendLine("        {");
            PutString(sb, code, tag.Show);
            sb.AppendLine("        }");
        }

        // Relations: link rows to entities outside the scene are left out of both the count and the rows.
        sb.AppendLine("        uint _rn = 0u;");
        foreach (SceneRelationCode rel in code.Relations)
        {
            sb.AppendLine("        {");
            sb.AppendLine($"            {SpineRelations.Range(rel.Emitted)} _rg = _spineRelations_{rel.Emitted}(_id);");
            sb.AppendLine("            for (uint _k = 0u; _k < _rg.count; _k++)");
            sb.AppendLine("            {");
            sb.AppendLine($"                {rel.Emitted} _rv = _rg[_k];");
            if (rel.Link)
                sb.AppendLine($"                if (_spineSceneLocal(scene, _rv.{rel.Key}.id, _n) == 0u) continue;");
            sb.AppendLine("                _rn++;");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
        }
        Put(sb, "_rn");
        foreach (SceneRelationCode rel in code.Relations)
        {
            sb.AppendLine("        {");
            sb.AppendLine($"            {SpineRelations.Range(rel.Emitted)} _rg = _spineRelations_{rel.Emitted}(_id);");
            sb.AppendLine("            for (uint _k = 0u; _k < _rg.count; _k++)");
            sb.AppendLine("            {");
            sb.AppendLine($"                {rel.Emitted} _rv = _rg[_k];");
            if (rel.Link)
                sb.AppendLine($"                if (_spineSceneLocal(scene, _rv.{rel.Key}.id, _n) == 0u) continue;");
            PutString(sb, code, rel.Show);
            Put(sb, $"{rel.Fields.Count}u");
            foreach (SceneFieldCode field in rel.Fields)
                EmitField(sb, code, field, $"_rv.{field.Name}", "_n");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
        }
        sb.AppendLine("    }");
        sb.AppendLine("    if (at < 3u) return false;");
        sb.AppendLine("    o[2] = at;");
        sb.AppendLine("    return true;");
        sb.AppendLine("}");
    }

    private static void EmitField(StringBuilder sb, SpineSceneCode code, SceneFieldCode field, string access, string n)
    {
        PutString(sb, code, field.Name);
        PutString(sb, code, field.Type);
        Put(sb, $"{SpineSavedFields.Words(field.Type)}u");
        foreach (string word in SpineSceneCode.WordExprs(field.Type, access, id => $"_spineSceneLocal(scene, {id}, {n})"))
            Put(sb, word);
    }

    private static void Put(StringBuilder sb, string expression)
    {
        sb.AppendLine($"    if (at >= cap) return false; o[at++] = {expression};");
    }

    private static void PutString(StringBuilder sb, SpineSceneCode code, string text)
    {
        List<uint> words = SpineSceneCode.EncodeString(text);
        sb.AppendLine($"    if (at + {words.Count}u > cap) return false;");
        sb.AppendLine($"    o[at] = {words[0]}u;");
        for (int k = 1; k < words.Count; k++)
            sb.AppendLine($"    o[at + {k}u] = 0x{words[k]:X8}u;");
        sb.AppendLine($"    at += {words.Count}u;");
    }
}
