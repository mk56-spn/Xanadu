using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang.Compiler;
using XSlang.Frames;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The edit step's part for the entities of <c>scene</c> blocks (<see cref="SpineEdits"/>), which an editor keeps the source
/// of: one of the palette's widgets spawned as a scene spawns its own (<see cref="ScenePalette"/>), the number it is known by
/// (<see cref="SceneBlocks.NumberPrefix"/>), a place given by the child to go before, and copies that have numbers of their own
/// but no name: a name is a tag, and the source gives a copy none.
/// </summary>
internal static class SpineEditScene
{
    /// <summary>Whether a component is the one that numbers a scene's entities.</summary>
    public static bool Numbers(string component) => component.Contains(SceneBlocks.NumberPrefix, System.StringComparison.Ordinal);

    /// <summary>The tags that are names in a scene: written on the line of the scene's numbers (<see cref="SceneBlocks.Lowered"/>).</summary>
    public static IReadOnlyList<int> Names(SpineIr ir, SpineSlots slots)
    {
        HashSet<(string, int)> scenes = [.. ir.Components.Where(c => Numbers(c.Name)).Select(c => (c.SourceLabel, c.Line))];
        return [.. ir.Tags.Where(t => scenes.Contains((t.SourceLabel, t.Line))).Select(t => slots.Tags.First(s => s.Name == t.Name).Kind)];
    }

    public static void Emit(StringBuilder sb, SpineEditCode code, SpineTables tables)
    {
        int[] numbers = [.. code.Components.Where(c => Numbers(c.Name)).Select(c => c.Kind)];
        tables.Add("EdSceneKinds", numbers.Concat(code.SceneNames).Select(k => $"{k}u"));
        tables.Number("_spineEdNumberKinds", numbers.Length);
        tables.Number("_spineEdSceneKindCount", numbers.Length + code.SceneNames.Count);
        string spawn = code.Palette is { } palette
            ? $"return {palette}(entry);"
            : "Entity none = { SPINE_NONE, 0u }; return none;";
        sb.AppendLine($$"""
            // ── The entities of scenes (SpineEditScene) ──
            bool _spineEdSceneKind(uint kind, uint from, uint end)
            {
                bool among = false;
                for (uint k = from; k < end; k++) among = among || _spineEdSceneKinds()[k] == kind;
                return among;
            }
            bool _spineEdNumbers(uint kind) { return _spineEdSceneKind(kind, 0u, _spineEdNumberKinds); }
            bool _spineEdNames(uint kind) { return _spineEdSceneKind(kind, _spineEdNumberKinds, _spineEdSceneKindCount); }
            Entity _spineEdPalette(uint entry) { {{spawn}} }
            /// The child to go before as an index: the one the moved entity has once it is there. After the last when it isn't
            /// the parent's child. Written into the row, so a redo asks for the same place.
            void _spineEdBefore(uint* row)
            {
                uint before = row[ED_R_BEFORE], id = row[ED_R_ENTITY];
                if (row[ED_R_INDEX] == ED_LAST)
                    row[ED_R_INDEX] = row[ED_R_TARGET] == SPINE_NONE ? SPINE_NONE : childCount(row[ED_R_TARGET]) - (_spineTreeRows()[id].parent == row[ED_R_TARGET] ? 1u : 0u);
                if (before == SPINE_NONE) return;
                row[ED_R_BEFORE] = SPINE_NONE;
                if (!_spineAlive(before) || _spineTreeRows()[before].parent != row[ED_R_TARGET] || row[ED_R_TARGET] == SPINE_NONE) return;
                uint index = _spineTreeRows()[before].index;
                if (row[ED_R_OP] == ED_OP_REPARENT && _spineTreeRows()[id].parent == row[ED_R_TARGET] && _spineTreeRows()[id].index < index) index -= 1u;
                row[ED_R_INDEX] = index;
            }
            /// A scene's number put on an entity, or changed in place: the journal has nothing of it.
            void _spineEdNumber(uint* j, uint* row)
            {
                uint id = row[ED_R_ENTITY], kind = row[ED_R_KIND];
                if (!_spineEdNumbers(kind)) { _spineEdRefuse(j, ED_S_BADKIND); return; }
                _spineEdWrite(id, kind, 0u, 2u, row + ED_R_NUMBER); // The shape is the word after.
                j[ED_H_MODE] = ED_M_NONE;
            }
            /// A spawn's entity: made of one of the palette's widgets or of nothing, with id `id` again when it is a redo.
            Entity _spineEdMake(uint* row, bool again)
            {
                uint entry = row[ED_R_ENTRY], id = row[ED_R_NEWID];
                // A redo's id is out of the free stack already: the one spawn here takes it.
                if (again) _spineIdsFrom(uint2(0u, id), 0u);
                Entity e = entry == SPINE_NONE ? _spineSpawn() : _spineEdPalette(entry);
                _spineTakenNext = SPINE_NONE;
                if (e.id < SPINE_ENTITIES && row[ED_R_KIND] != SPINE_NONE)
                    _spineEdWrite(e.id, row[ED_R_KIND], 0u, 2u, row + ED_R_NUMBER);
                return e;
            }
            """);
    }
}
