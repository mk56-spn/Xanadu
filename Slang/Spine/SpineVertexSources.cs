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
    public static string QuadVertex => $$"""
        [shader("vertex")]
        SpineCornerOut {{SpineSlangCodegen.QuadEntry}}(uint vid : SV_VertexID, uint baseInstance : SV_StartInstanceLocation)
        {
            static const float2 corners[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
            float2 uv = corners[vid % 6u];
            float4 box = {{QuadBox}};
            float4 cut = {{QuadCut}};
            float2 at = box.xy + uv * box.zw, kept = min(max(at, cut.xy), cut.zw);
            if (any(kept != at)) uv = (kept - box.xy) / max(box.zw, 1e-6);
            float2 local = (uv - 0.5) * box.zw;
            {{QuadTurn}}
            SpineCorner c = SpineCorner(vid, baseInstance, turned);
            c.place(kept, uv, local, box.zw);
            return c.o;
        }
        """;

    /// <summary>
    /// Which vertex stage draws an entity: the first corner system whose columns and tags it wears (with a <c>DynamicMesh</c>),
    /// an instance a primitive; else the full-target quad. Returns the source (0 = quad) and the draw's size.
    /// </summary>
    public static string VertexSource(SpineIr ir, SpineSlots slots, SpineStatics statics, SpineTables tables)
    {
        List<uint>[] needs = [.. ir.CornerSystems.Select(c => (List<uint>)[.. c.Corner.Columns.Select(col => col.Type).Concat(c.Corner.With ?? [])
            .Select(name => SpineKinds.Of(slots, name)).OfType<uint>()])];
        int width = Math.Max(1, needs.Select(n => n.Count).DefaultIfEmpty(0).Max());
        tables.Number("_spineCornerSources", needs.Length);
        tables.Number("_spineCornerKinds", width);
        tables.Add("CornerWears", needs.SelectMany(n => Enumerable.Range(0, width).Select(k => k < n.Count ? $"{n[k]}u" : "0xFFFFFFFFu")));
        // A count that is the same in every frame is a number of the game's; one that isn't is worked out here.
        tables.Add("CornerCounts", ir.CornerSystems.Select(c => statics.Fixed(c.Corner.Count) ? $"uint({c.Corner.Count})" : "0u"));
        var sb = new StringBuilder();
        sb.AppendLine("uint _spineCornersOf(uint source, uint id)\n{\n    switch (source)\n    {");
        foreach ((int c, SpineCornerSystem sys) in ir.CornerSystems.Index().Where(s => !statics.Fixed(s.Item.Corner.Count)))
            sb.AppendLine($"    case {c}u: return uint({sys.Corner.Count});");
        sb.AppendLine($$"""
                default: return _spineCornerCounts()[source];
                }
            }
            uint _spineVertexSource(uint id, out uint corners, out uint primitives)
            {
                for (uint c = 0u; c < _spineCornerSources && _spineHasKind(id, {{SpineLink.Component(DynamicMesh.Name)}}); c++)
                {
                    bool fits = true;
                    for (uint k = 0u; k < _spineCornerKinds; k++)
                    {
                        uint kind = _spineCornerWears()[c * _spineCornerKinds + k];
                        if (kind != 0xFFFFFFFFu && !_spineHasKind(id, kind)) fits = false;
                    }
                    if (!fits) continue;
                    corners = _spineCornersOf(c, id);
                    primitives = _spineAt_{{DynamicMesh.Name}}(id)->count;
                    return c + 1u;
                }
            """);

        // No geometry, nothing drawn: a DrawRect is the only way a fragment-only entity covers pixels.
        sb.AppendLine($"    corners = 6u; primitives = _spineHasKind(id, {SpineLink.Component(DrawBounds.Rect)}) || _spineHasKind(id, {SpineLink.Tag(DrawBounds.Fill)}) ? 1u : 0u; return 0u;");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>
    /// Whether any of an entity's quad is on the target: <c>FillsTarget</c> always is, and a <c>DrawRect</c> is when
    /// its rect, cut by its <c>cut</c> and by the target, has area left (what the quad's corners would cover).
    /// </summary>
    public static string QuadShown => $$"""
        bool _spineQuadShown(uint e)
        {
            if (_spineHasKind(e, {{SpineLink.Tag(DrawBounds.Fill)}}) || !_spineHasKind(e, {{SpineLink.Component(DrawBounds.Rect)}})) return true;
            float4 b = _spineAt_{{DrawBounds.Rect}}(e)->rect, c = _spineAt_{{DrawBounds.Rect}}(e)->cut;
            float2 lo = max(min(b.xy, b.xy + b.zw), c.xy);
            float2 hi = min(max(b.xy, b.xy + b.zw), c.zw);
            if (any(lo >= hi)) return false;
            {{ShownTurned}}
            lo = max(lo, float2(0.0, 0.0));
            hi = min(hi, screenSize);
            return all(lo < hi);
        }

        """;

    /// <summary>What of the target the cut rect's corners span once turned, inside <c>outside</c>.</summary>
    private static string ShownTurned => $$"""
        if (_spineHasKind(e, {{SpineLink.Component(DrawBounds.Turn)}}) && _spineAt_{{DrawBounds.Turn}}(e)->turned != 0u) {
            {{DrawBounds.Turn}} t = *_spineAt_{{DrawBounds.Turn}}(e);
            float2 x0 = t.axes.xy * lo.x, x1 = t.axes.xy * hi.x, y0 = t.axes.zw * lo.y, y1 = t.axes.zw * hi.y;
            lo = max(min(x0, x1) + min(y0, y1) + t.move, t.outside.xy);
            hi = min(max(x0, x1) + max(y0, y1) + t.move, t.outside.zw);
        }
        """;

    /// <summary>The quad's rect: the whole target for <c>FillsTarget</c>, else the entity's <c>DrawRect</c>.</summary>
    private static string QuadBox =>
        $"_spineHasKind(baseInstance, {SpineLink.Tag(DrawBounds.Fill)}) ? float4(0.0, 0.0, screenSize) : _spineAt_{DrawBounds.Rect}(baseInstance)->rect";

    /// <summary>What the quad is cut to: the <c>DrawRect</c>'s <c>cut</c>; nothing cuts <c>FillsTarget</c>.</summary>
    private static string QuadCut =>
        $"_spineHasKind(baseInstance, {SpineLink.Tag(DrawBounds.Fill)}) ? float4(-1e9, -1e9, 1e9, 1e9) : _spineAt_{DrawBounds.Rect}(baseInstance)->cut";

    /// <summary>The bit of a quad's <c>primId</c>, else 0, that says it is turned, so its pixels ask nothing more.</summary>
    private const string TurnedBit = "0x80000000u";

    /// <summary>Moves the cut quad's corner by the entity's <c>DrawTurn</c>.</summary>
    private static string QuadTurn => $$"""
        uint turned = 0u;
        if (_spineHasKind(baseInstance, {{SpineLink.Component(DrawBounds.Turn)}}) && _spineAt_{{DrawBounds.Turn}}(baseInstance)->turned != 0u) {
                {{DrawBounds.Turn}} t = *_spineAt_{{DrawBounds.Turn}}(baseInstance);
                kept = t.axes.xy * kept.x + t.axes.zw * kept.y + t.move;
                turned = {{TurnedBit}};
            }
        """;

    /// <summary>Drops a turned quad's pixel past <c>outside</c>: its corners couldn't be cut to it.</summary>
    public static string PixelTurned => $$"""
            if ((_in.primId & {{TurnedBit}}) != 0u) {
                float4 _outside = _spineAt_{{DrawBounds.Turn}}(_in.entityId)->outside;
                if (any(_in.svPos.xy < _outside.xy) || any(_in.svPos.xy >= _outside.zw)) discard;
                _in.primId = 0u;
            }
        """;

    public static int IndexOf(SpineSlots slots, string component)
    {
        foreach (SpineComponentSlot c in slots.Components)
            if (c.Name == component)
                return c.Kind;
        return -1;
    }
}
