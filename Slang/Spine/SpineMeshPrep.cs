using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Draw prep's part for meshlet systems (Docs/xslang/lighting.md §4 step 1): which mesh pairs each look has
/// (<see cref="SpinePairs.Mesh"/>), the kinds an entity must wear for each, how many meshlets it takes (the system's
/// <c>parts</c>, worked out over the entity's columns), and <c>_spineMeshDraw</c>, which counts them into the pair's
/// command and writes an <c>(entity, part)</c> record each.
/// </summary>
internal static class SpineMeshPrep
{
    private const string None = "0xFFFFFFFFu";

    public static string Draws(SpineIr ir, SpineSlots slots, SpineNames names, SpineOwners owners, SpineLink link, SpineTables tables)
    {
        IReadOnlyList<SpineMeshPair> pairs = SpinePairs.Mesh(ir);
        int looks = Math.Max(1, ir.FragmentSystems.Count);
        var ranges = new string[2 * looks];
        for (int f = 0; f < looks; f++)
        {
            int first = pairs.Count, last = pairs.Count;
            for (int p = 0; p < pairs.Count; p++)
                if (pairs[p].Fragment == f)
                {
                    first = Math.Min(first, p);
                    last = p + 1;
                }
            ranges[2 * f] = $"{(first == pairs.Count ? 0 : first)}u";
            ranges[2 * f + 1] = $"{(first == pairs.Count ? 0 : last)}u";
        }

        List<uint>[] kinds = [.. pairs.Select(p => Kinds(ir.GeometrySystems[p.Geometry], slots))];
        int width = Math.Max(1, kinds.Select(k => k.Count).DefaultIfEmpty(0).Max());
        var wears = new List<string>();
        foreach (List<uint> k in kinds)
            for (int c = 0; c < width; c++)
                wears.Add(c < k.Count ? $"{k[c]}u" : None);
        tables.Number("_spineMeshPairs", pairs.Count);
        tables.Number("_spineMeshKinds", width);
        tables.Add("MeshRanges", ranges, 2);
        tables.Add("MeshWears", wears);
        tables.Add("MeshSystems", pairs.Select(p => $"{p.Geometry}u"));
        var sb = new StringBuilder();
        sb.Append(Parts(ir, pairs, slots, names, owners, link));
        sb.AppendLine($$"""
            /// Draws entity e with look s over the first of the look's meshlet systems whose columns it wears: its parts
            /// counted into the pair's command, a record each. False when none fits, so prep draws it another way.
            bool _spineMeshDraw(uint s, uint e, bool opaque)
            {
                for (uint p = _spineMeshRanges()[s].x; p < _spineMeshRanges()[s].y; p++)
                {
                    bool fits = true;
                    for (uint c = 0u; c < _spineMeshKinds; c++)
                    {
                        uint kind = _spineMeshWears()[p * _spineMeshKinds + c];
                        if (kind != {{None}} && !_spineWears(e, kind)) fits = false;
                    }
                    if (!fits) continue;
                    uint parts = _spineMeshParts(_spineMeshSystems()[p], e);
                    SpineDrawCmd* cmds = _spineCmds(opaque ? {{SpinePlan.OpaqueMeshCommandsSlot}}u : {{SpinePlan.OrderedMeshCommandsSlot}}u);
                    uint first;
                    InterlockedAdd(cmds[p].vertexCount, parts, first);
                    for (uint k = 0u; k < parts; k++)
                    {
                        uint slot = first + k;
                        if (slot >= _spineFrame.meshlets) break;
                        _spineMeshlets()[p * _spineFrame.meshlets + slot] = uint2(e, k);
                    }
                    return true;
                }
                return false;
            }
            """);
        return sb.ToString();
    }

    /// <summary>The kinds of every column, and tag or prefab a meshlet system is <c>with</c>: an entity drawn by it wears them all.</summary>
    private static List<uint> Kinds(SpineGeometrySystem sys, SpineSlots slots) =>
        [.. (sys.Meshlet.Columns ?? []).Select(c => c.Type).Concat(sys.Meshlet.With ?? []).Select(name => SpineKinds.Of(slots, name)).OfType<uint>()];

    /// <summary>
    /// <c>_spineMeshParts(system, e)</c>: a meshlet system's <c>parts</c> expression over the entity's columns, read as its
    /// body reads them; 1 for a system without one.
    /// </summary>
    private static string Parts(SpineIr ir, IReadOnlyList<SpineMeshPair> pairs, SpineSlots slots, SpineNames names, SpineOwners owners, SpineLink link)
    {
        var sb = new StringBuilder();
        sb.AppendLine("uint _spineMeshParts(uint system, uint id)");
        sb.AppendLine("{");
        // The engine's whether this game draws them or not: prep is then the same in every game with those modules.
        IEnumerable<int> known = Enumerable.Range(0, ir.GeometrySystems.Count).Where(g => owners.IsEngine(owners.Of(ir.GeometrySystems[g].SourceLabel)) || pairs.Any(p => p.Geometry == g));
        foreach (int g in known.OrderBy(g => ir.GeometrySystems[g].Name, StringComparer.Ordinal))
        {
            SpineGeometrySystem geom = ir.GeometrySystems[g];
            MeshletDomain d = geom.Meshlet;
            if (d.Parts is not { } parts || d.Entity is not { } entity)
                continue;
            sb.AppendLine($"    if (system == {link.Uint(SpineLink.Plan, $"_spineMeshAt_{geom.Name}", g, owners.IsEngine(owners.Of(geom.SourceLabel)))})");
            sb.AppendLine("    {");
            sb.AppendLine($"        Entity {entity} = {{ id, _spineNodes()[id].rev }};");
            foreach (Column col in d.Columns ?? [])
                if (slots.Components.Any(c => c.Name == col.Type))
                    sb.AppendLine($"        {col.Type} {col.Name} = _spineRead_{col.Type}({entity});");
            string expr = SpineBodyLowerer.Lower(parts, slots.Components, slots.BareNames, isFragment: false, names: names, indexes: slots.Indexes, label: geom.SourceLabel, startLine: geom.BodyLine).Trim();
            sb.AppendLine($"        return uint({expr});");
            sb.AppendLine("    }");
        }
        sb.AppendLine("    return 1u;");
        sb.AppendLine("}");
        return sb.ToString();
    }
}
