using System.Collections.Generic;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The shared header's scene part (<see cref="SpineScene"/>): the name matcher helpers, the save and load functions
/// and the one-thread step that reads the host's request from the inbox and answers a save in the outbox. Empty for a
/// plan without a <c>SceneId</c> component.
/// </summary>
internal static class SpineSceneHeader
{
    public static string Emit(SpineSlots slots)
    {
        SpineSceneCode? code = slots.Scene;
        if (code is null)
            return "";
        var sb = new StringBuilder(8192);
        sb.AppendLine("// Scenes, prefabs and saving (SpineScene): the built-in scene step.");
        sb.AppendLine("""
            uint _spineSceneSkipName(uint* p, uint at, uint words)
            {
                if (at >= words) return words + 1u;
                uint w = (p[at] + 3u) / 4u;
                if (at + 1u + w > words) return words + 1u;
                return at + 1u + w;
            }
            uint _spineSceneNextName(uint* p, uint at) { return at + 1u + (p[at] + 3u) / 4u; }
            """);
        sb.AppendLine($$"""
            uint _spineSceneLocal(uint scene, uint targetId, uint n)
            {
                if (targetId >= SPINE_ENTITIES) return 0u;
                for (uint i = 0u; i < n; i++)
                {
                    Entity t = {{code.IndexEntity}}(scene, i);
                    if (t.id == targetId) return i + 1u;
                }
                return 0u;
            }
            Entity _spineSceneResolve(uint* map, uint count, uint local)
            {
                if (local == 0u || local > count) return ENTITY_NONE;
                return entityOf(map[local - 1u]);
            }
            """);
        for (int i = 0; i < code.Strings.Count; i++)
            EmitMatch(sb, i, SpineSceneCode.EncodeString(code.Strings[i]));
        SpineSceneSave.Emit(sb, code);
        SpineSceneLoad.Emit(sb, code);
        sb.AppendLine($$"""
            void _spineSceneStep()
            {
                uint* _in = _spineInbox_{{SpineScene.Inbox}}();
                uint _nin = _spineCount_{{SpineScene.Inbox}}();
                if (_nin < {{SpineScene.RequestHeaderWords}}u) return;
                uint _num = _in[0], _op = _in[1], _scene = _in[2], _extra = _in[3], _count = _in[4];
                if (_op == {{SpineScene.OpSave}}u)
                {
                    uint* _out = _spineOutbox_{{SpineScene.Outbox}}();
                    bool _ok = _spineSceneSave(_out + {{SpineScene.ResponseHeaderWords}}u, {{SpineScene.OutboxWords - SpineScene.ResponseHeaderWords}}u, _scene);
                    _out[0] = _num; _out[1] = _ok ? 1u : 0u; _out[2] = _scene; _out[3] = _ok ? _out[6] : 0u;
                    return;
                }
                if ((_op == {{SpineScene.OpLoad}}u || _op == {{SpineScene.OpInstance}}u) && _nin >= {{SpineScene.RequestHeaderWords}}u
                    && _count <= _nin - {{SpineScene.RequestHeaderWords}}u)
                    _spineSceneLoad(_scene, _op == {{SpineScene.OpInstance}}u ? _extra : 0u, _in + {{SpineScene.RequestHeaderWords}}u, _count);
            }
            """);
        return sb.ToString();
    }

    private static void EmitMatch(StringBuilder sb, int id, List<uint> words)
    {
        sb.AppendLine($"bool _spineSceneIs_{id}(uint* p, uint at)");
        sb.AppendLine("{");
        sb.AppendLine($"    if (p[at] != {words[0]}u) return false;");
        for (int k = 1; k < words.Count; k++)
            sb.AppendLine($"    if (p[at + {k}u] != 0x{words[k]:X8}u) return false;");
        sb.AppendLine("    return true;");
        sb.AppendLine("}");
    }
}
