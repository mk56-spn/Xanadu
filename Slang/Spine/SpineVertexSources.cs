using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>The vertex stages a fragment system draws an entity with: a corner system's primitives, or the quad over its <c>DrawRect</c>.</summary>
internal static class SpineVertexSources
{
    /// <summary>
    /// Six corners over the entity's <c>DrawRect</c> (its part inside <c>cut</c>), or over the whole target when it wears <c>FillsTarget</c>: the
    /// vertex stage of fragments drawn without a corner system (first instance = the entity).
    /// </summary>
    public static string QuadVertex(SpineSlots slots) => $$"""
        [shader("vertex")]
        SpineCornerOut {{SpineSlangCodegen.QuadEntry}}(uint vid : SV_VertexID, uint baseInstance : SV_StartInstanceLocation)
        {
            static const float2 corners[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
            float2 uv = corners[vid % 6u];
            float4 box = {{QuadBox(slots)}};
            float4 cut = {{QuadCut(slots)}};
            float2 at = box.xy + uv * box.zw, kept = min(max(at, cut.xy), cut.zw);
            if (any(kept != at)) uv = (kept - box.xy) / max(box.zw, 1e-6);
            float2 local = (uv - 0.5) * box.zw;
            {{QuadTurn(slots)}}
            SpineCorner c = SpineCorner(vid, baseInstance, 0u);
            c.place(kept, uv, local, box.zw);
            return c.o;
        }
        """;

    /// <summary>
    /// Which vertex stage draws an entity: the first corner system whose columns and tags it wears (with a <c>DynamicMesh</c>),
    /// an instance a primitive; else the full-target quad. Returns the source (0 = quad) and the draw's size.
    /// </summary>
    public static string VertexSource(SpineIr ir, SpineSlots slots)
    {
        var sb = new StringBuilder();
        sb.AppendLine("uint _spineVertexSource(uint id, out uint corners, out uint primitives)");
        sb.AppendLine("{");
        for (int c = 0; c < ir.CornerSystems.Count; c++)
        {
            CornerDomain d = ir.CornerSystems[c].Corner;
            var needs = new List<string> { $"_spineHasKind(id, {SpineLink.Component(DynamicMesh.Name)})" };
            foreach (Column col in d.Columns)
                if (IndexOf(slots, col.Type) >= 0)
                    needs.Add($"_spineHasKind(id, {SpineLink.Component(col.Type)})");
            foreach (string tag in d.With ?? [])
                if (KindOf(slots, tag) >= 0)
                    needs.Add($"_spineHasKind(id, {SpineLink.Tag(tag)})");
            sb.AppendLine($"    if ({string.Join(" && ", needs)})");
            sb.AppendLine($"    {{ corners = uint({d.Count}); primitives = _spineAt_{DynamicMesh.Name}(id)->count; return {c + 1}u; }}");
        }

        // No geometry, nothing drawn: a DrawRect is the only way a fragment-only entity covers pixels.
        List<string> covers = [];
        if (IndexOf(slots, DrawBounds.Rect) >= 0)
            covers.Add($"_spineHasKind(id, {SpineLink.Component(DrawBounds.Rect)})");
        if (KindOf(slots, DrawBounds.Fill) >= 0)
            covers.Add($"_spineHasKind(id, {SpineLink.Tag(DrawBounds.Fill)})");
        sb.AppendLine($"    corners = 6u; primitives = {(covers.Count > 0 ? $"({string.Join(" || ", covers)}) ? 1u : 0u" : "0u")}; return 0u;");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>
    /// Whether any of an entity's quad is on the target: <c>FillsTarget</c> always is, and a <c>DrawRect</c> is when
    /// its rect, cut by its <c>cut</c> and by the target, has area left (what the quad's corners would cover).
    /// </summary>
    public static string QuadShown(SpineSlots slots)
    {
        int rect = IndexOf(slots, DrawBounds.Rect), fill = KindOf(slots, DrawBounds.Fill);
        string filled = fill >= 0 ? $"    if (_spineHasKind(e, {SpineLink.Tag(DrawBounds.Fill)})) return true;\n" : "";
        string body = rect < 0 ? "    return true;\n" : $$"""
                if (!_spineHasKind(e, {{SpineLink.Component(DrawBounds.Rect)}})) return true;
                float4 b = _spineAt_{{DrawBounds.Rect}}(e)->rect, c = _spineAt_{{DrawBounds.Rect}}(e)->cut;
                float2 lo = max(min(b.xy, b.xy + b.zw), c.xy);
                float2 hi = min(max(b.xy, b.xy + b.zw), c.zw);
                if (any(lo >= hi)) return false;
                float4 ax = _spineAt_{{DrawBounds.Rect}}(e)->axes;
                if (any(ax != float4(0.0, 0.0, 0.0, 0.0))) {
                    float2 mv = _spineAt_{{DrawBounds.Rect}}(e)->move;
                    float4 outClip = _spineAt_{{DrawBounds.Rect}}(e)->outside;
                    float2 p0 = float2(ax.x * lo.x + ax.z * lo.y, ax.y * lo.x + ax.w * lo.y) + mv;
                    float2 p1 = float2(ax.x * hi.x + ax.z * lo.y, ax.y * hi.x + ax.w * lo.y) + mv;
                    float2 p2 = float2(ax.x * lo.x + ax.z * hi.y, ax.y * lo.x + ax.w * hi.y) + mv;
                    float2 p3 = float2(ax.x * hi.x + ax.z * hi.y, ax.y * hi.x + ax.w * hi.y) + mv;
                    lo = max(min(min(p0, p1), min(p2, p3)), outClip.xy);
                    hi = min(max(max(p0, p1), max(p2, p3)), outClip.zw);
                }
                lo = max(lo, float2(0.0, 0.0));
                hi = min(hi, screenSize);
                return all(lo < hi);

            """;
        return $"bool _spineQuadShown(uint e)\n{{\n{filled}{body}}}\n";
    }

    /// <summary>The quad's rect: the whole target for <c>FillsTarget</c>, else the entity's <c>DrawRect</c>.</summary>
    private static string QuadBox(SpineSlots slots)
    {
        string rect = IndexOf(slots, DrawBounds.Rect) >= 0 ? $"_spineAt_{DrawBounds.Rect}(baseInstance)->rect" : "float4(0.0, 0.0, 0.0, 0.0)";
        int fill = KindOf(slots, DrawBounds.Fill);
        return fill >= 0 ? $"_spineHasKind(baseInstance, {SpineLink.Tag(DrawBounds.Fill)}) ? float4(0.0, 0.0, screenSize) : {rect}" : rect;
    }

    /// <summary>What the quad is cut to: the <c>DrawRect</c>'s <c>cut</c>; nothing cuts <c>FillsTarget</c>.</summary>
    private static string QuadCut(SpineSlots slots)
    {
        const string everything = "float4(-1e9, -1e9, 1e9, 1e9)";
        string cut = IndexOf(slots, DrawBounds.Rect) >= 0 ? $"_spineAt_{DrawBounds.Rect}(baseInstance)->cut" : everything;
        int fill = KindOf(slots, DrawBounds.Fill);
        return fill >= 0 ? $"_spineHasKind(baseInstance, {SpineLink.Tag(DrawBounds.Fill)}) ? {everything} : {cut}" : cut;
    }

    /// <summary>Turns the cut quad corner by <c>DrawRect.axes</c> and <c>move</c> when non-zero; leaves <c>FillsTarget</c> untouched.</summary>
    private static string QuadTurn(SpineSlots slots)
    {
        if (IndexOf(slots, DrawBounds.Rect) < 0) return "";
        int fill = KindOf(slots, DrawBounds.Fill);
        string guard = fill >= 0 ? $"!_spineHasKind(baseInstance, {SpineLink.Tag(DrawBounds.Fill)}) && " : "";
        return $$"""
            float4 _ax = _spineAt_{{DrawBounds.Rect}}(baseInstance)->axes;
            if ({{guard}}any(_ax != float4(0.0, 0.0, 0.0, 0.0))) {
                float2 _mv = _spineAt_{{DrawBounds.Rect}}(baseInstance)->move;
                kept = float2(_ax.x * kept.x + _ax.z * kept.y, _ax.y * kept.x + _ax.w * kept.y) + _mv;
            }
            """;
    }

    public static int IndexOf(SpineSlots slots, string component)
    {
        foreach (SpineComponentSlot c in slots.Components)
            if (c.Name == component)
                return c.Kind;
        return -1;
    }

    /// <summary>A component's or a tag's kind; -1 when the plan has neither.</summary>
    public static int AnyKind(SpineSlots slots, string name) => IndexOf(slots, name) is var component and >= 0 ? component : KindOf(slots, name);

    public static int KindOf(SpineSlots slots, string tag) => slots.Tags.FirstOrDefault(t => t.Name == tag) is { } found ? found.Kind : -1;
}
