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

    public static string Tables(SpineIr ir, SpineSlots slots, SpineNames names)
    {
        IReadOnlyList<SpineMeshPair> pairs = SpinePairs.Mesh(ir);
        int looks = Math.Max(1, ir.FragmentSystems.Count);
        var from = new string[looks];
        var to = new string[looks];
        for (int f = 0; f < looks; f++)
        {
            int first = pairs.Count, last = pairs.Count;
            for (int p = 0; p < pairs.Count; p++)
                if (pairs[p].Fragment == f)
                {
                    first = Math.Min(first, p);
                    last = p + 1;
                }
            from[f] = $"{(first == pairs.Count ? 0 : first)}u";
            to[f] = $"{(first == pairs.Count ? 0 : last)}u";
        }

        List<int>[] kinds = [.. pairs.Select(p => Kinds(ir.GeometrySystems[p.Geometry], slots))];
        int width = Math.Max(1, kinds.Select(k => k.Count).DefaultIfEmpty(0).Max());
        var wears = new List<string>();
        foreach (List<int> k in kinds)
            for (int c = 0; c < width; c++)
                wears.Add(c < k.Count ? $"{k[c]}u" : None);
        if (wears.Count == 0)
            wears.Add(None);

        var sb = new StringBuilder();
        sb.AppendLine($"static const uint _spineMeshFrom[{looks}] = {{ {string.Join(", ", from)} }};");
        sb.AppendLine($"static const uint _spineMeshTo[{looks}] = {{ {string.Join(", ", to)} }};");
        sb.AppendLine($"static const uint _spineMeshWears[{wears.Count}] = {{ {string.Join(", ", wears)} }};");
        sb.Append(Parts(ir, pairs, slots, names));
        sb.AppendLine($$"""
            /// Draws entity e with look s over the first of the look's meshlet systems whose columns it wears: its parts
            /// counted into the pair's command, a record each. False when none fits, so prep draws it another way.
            bool _spineMeshDraw(uint s, uint e, bool opaque, SpineWorldMeta* world)
            {
                for (uint p = _spineMeshFrom[s]; p < _spineMeshTo[s]; p++)
                {
                    bool fits = true;
                    for (uint c = 0u; c < {{width}}u; c++)
                    {
                        uint kind = _spineMeshWears[p * {{width}}u + c];
                        if (kind != {{None}} && !_spineWears(e, kind)) fits = false;
                    }
                    if (!fits) continue;
                    uint parts = _spineMeshParts(p, e);
                    SpineDrawCmd* cmds = _spineCmds(opaque ? {{SpinePlan.OpaqueMeshCommandsSlot}}u : {{SpinePlan.OrderedMeshCommandsSlot}}u);
                    uint first;
                    InterlockedAdd(cmds[p].vertexCount, parts, first);
                    for (uint k = 0u; k < parts; k++)
                    {
                        uint slot = first + k;
                        if (slot >= {{SpinePlan.MeshletsPerPair}}u) { _spineFail(SPINE_ERR_MESHLETS, slot + 1u); break; }
                        world->meshlets[p * {{SpinePlan.MeshletsPerPair}}u + slot] = uint2(e, k);
                    }
                    return true;
                }
                return false;
            }
            """);
        return sb.ToString();
    }

    /// <summary>The kinds of every column and <c>with</c> tag a meshlet system names: an entity drawn by it wears them all.</summary>
    private static List<int> Kinds(SpineGeometrySystem sys, SpineSlots slots) =>
    [
        .. (sys.Meshlet.Columns ?? []).Select(c => slots.Components.FirstOrDefault(s => s.Name == c.Type)?.Kind ?? -1)
            .Concat((sys.Meshlet.With ?? []).Select(t => slots.Tags.FirstOrDefault(s => s.Name == t)?.Kind ?? -1))
            .Where(k => k >= 0),
    ];

    /// <summary>
    /// <c>_spineMeshParts(pair, e)</c>: a pair's <c>parts</c> expression over the entity's columns, read as its body
    /// reads them; 1 for a system without one.
    /// </summary>
    private static string Parts(SpineIr ir, IReadOnlyList<SpineMeshPair> pairs, SpineSlots slots, SpineNames names)
    {
        var sb = new StringBuilder();
        sb.AppendLine("uint _spineMeshParts(uint pair, uint id)");
        sb.AppendLine("{");
        sb.AppendLine("    switch (pair)");
        sb.AppendLine("    {");
        for (int p = 0; p < pairs.Count; p++)
        {
            MeshletDomain d = ir.GeometrySystems[pairs[p].Geometry].Meshlet;
            if (d.Parts is not { } parts || d.Entity is not { } entity)
                continue;
            sb.AppendLine($"    case {p}u:");
            sb.AppendLine("    {");
            sb.AppendLine($"        Entity {entity} = {{ id, _spineNodes()[id].rev }};");
            foreach (Column col in d.Columns ?? [])
                if (slots.Components.Any(c => c.Name == col.Type))
                    sb.AppendLine($"        {col.Type} {col.Name} = _spineRead_{col.Type}({entity});");
            SpineGeometrySystem geom = ir.GeometrySystems[pairs[p].Geometry];
            string expr = SpineBodyLowerer.Lower(parts, slots.Components, slots.Tags, isFragment: false, names: names, indexes: slots.Indexes, label: geom.SourceLabel, startLine: geom.BodyLine).Trim();
            sb.AppendLine($"        return uint({expr});");
            sb.AppendLine("    }");
        }
        sb.AppendLine("    default: return 1u;");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }
}
