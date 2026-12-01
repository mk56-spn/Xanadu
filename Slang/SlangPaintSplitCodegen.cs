using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// Emits idiomatic Xanadu Slang render-graph code from a <see cref="PaintSplitPlan"/>: tight
/// <c>[Draw(..., blend: mix|add|mul)]</c> bounding meshes drawn directly onto <c>frame</c> (or into an
/// <c>Image&lt;float4&gt;</c> plus a composite draw when post-processing follows).
/// </summary>
internal static partial class SlangPaintSplitCodegen
{
    [GeneratedRegex(@"^([A-Za-z_]\w*)\s*\.\s*(move|rotate|scale|anchor)\s*\(")]
    private static partial Regex MutateCall();

    [GeneratedRegex(@"\b[A-Za-z_]\w*\b")]
    private static partial Regex Ident();

    public static string Emit(string source, PaintSplitPlan plan)
    {
        var usedIds = new HashSet<string>(Ident().Matches(source).Select(m => m.Value), StringComparer.Ordinal);
        string Pick(string preferred)
        {
            if (usedIds.Add(preferred))
                return preferred;
            for (int n = 2; ; n++)
                if (usedIds.Add(preferred + n))
                    return preferred + n;
        }

        string? canvasMap = plan.NeedsComposite ? Pick("canvasMap") : null;
        bool needBox = plan.Layers.Any(l => l.Bound is BoxBound);
        bool needRotBox = plan.Layers.Any(l => l.Bound is RotatedBoxBound);
        string boxHelper = needBox ? Pick("quadOnBox") : "";
        string rotBoxHelper = needRotBox ? Pick("quadOnRotatedBox") : "";
        string inputParam = plan.InputParam ?? "i";

        var sb = new StringBuilder();
        if (canvasMap is not null)
        {
            sb.AppendLine($"Image<float4> {canvasMap};");
            sb.AppendLine();
        }

        if (needBox)
        {
            sb.AppendLine($$"""
                ItemVertex {{boxHelper}}(ItemVertex v, float2 centre, float2 halfSize)
                {
                    float2 pt = centre + (v.uv * 2 - 1) * halfSize;
                    v.position = v.rest.pixelAt(pt / v.rest.size + 0.5);
                    return v;
                }
                """);
            sb.AppendLine();
        }

        if (needRotBox)
        {
            sb.AppendLine($$"""
                ItemVertex {{rotBoxHelper}}(ItemVertex v, float2 centre, float2 halfSize, float angle)
                {
                    float2 d = (v.uv * 2 - 1) * halfSize;
                    float c = cos(angle), s = sin(angle);
                    float2 pt = centre + float2(d.x * c - d.y * s, d.x * s + d.y * c);
                    v.position = v.rest.pixelAt(pt / v.rest.size + 0.5);
                    return v;
                }
                """);
            sb.AppendLine();
        }

        var drawNames = new List<string>();
        if (plan.HasBackdrop)
        {
            string bgDraw = Pick("backdrop");
            string bgLook = Pick("backdropLook");
            drawNames.Add(bgDraw);
            sb.AppendLine($"[Draw(shade: {bgLook})]");
            sb.AppendLine($"ItemVertex {bgDraw}(ItemVertex v) => v;");
            sb.AppendLine();
            sb.AppendLine($"float4 {bgLook}(ItemInput {inputParam})");
            sb.AppendLine("{");
            sb.AppendLine($"    shading.canvas = {inputParam}.rest;");
            if (plan.CanvasParam is { } cp)
                sb.AppendLine($"    Canvas {cp} = {inputParam}.rest;");
            EmitSlice(sb, plan, IdentSet(plan.BackdropExpr), plan.ColourDeclIndex, toVertex: false);
            sb.AppendLine($"    return {ToFragment(plan.BackdropExpr, plan)};");
            sb.AppendLine("}");
            sb.AppendLine();
        }

        foreach (PaintLayer layer in plan.Layers)
        {
            string drawFn = Pick(layer.Name + "Mesh");
            string lookFn = Pick(layer.Name + "Look");
            drawNames.Add(drawFn);

            sb.AppendLine($"[Draw(shade: {lookFn}, blend: {layer.BlendMode})]");
            if (layer.Bound is FullQuadBound)
            {
                sb.AppendLine($"ItemVertex {drawFn}(ItemVertex v) => v;");
            }
            else
            {
                sb.AppendLine($"ItemVertex {drawFn}(ItemVertex v)");
                sb.AppendLine("{");
                EmitSlice(sb, plan, BoundIds(layer.Bound), layer.StatementIndex, toVertex: true);
                if (layer.Bound is BoxBound b)
                    sb.AppendLine($"    return {boxHelper}(v, {ToVertex(b.Centre, plan)}, {ToVertex(b.HalfSize, plan)});");
                else if (layer.Bound is RotatedBoxBound r)
                    sb.AppendLine($"    return {rotBoxHelper}(v, {ToVertex(r.Centre, plan)}, {ToVertex(r.HalfSize, plan)}, {ToVertex(r.Angle, plan)});");
                sb.AppendLine("}");
            }

            sb.AppendLine();
            sb.AppendLine($"float4 {lookFn}(ItemInput {inputParam})");
            sb.AppendLine("{");
            sb.AppendLine($"    shading.canvas = {inputParam}.rest;");
            if (plan.CanvasParam is { } cp)
                sb.AppendLine($"    Canvas {cp} = {inputParam}.rest;");
            EmitSlice(sb, plan, IdentSet(layer.PaintArgs), layer.StatementIndex, toVertex: false);
            sb.AppendLine("    colour _out = colours.transparent;");
            sb.AppendLine($"    _out.paint({ToFragment(layer.PaintArgs, plan)});");
            sb.AppendLine("    return _out;");
            sb.AppendLine("}");
            sb.AppendLine();
        }

        string? compDraw = null;
        if (plan.NeedsComposite && canvasMap is not null)
        {
            compDraw = Pick("composite");
            string compLook = Pick("compositeLook");
            sb.AppendLine($"[Draw(shade: {compLook})]");
            sb.AppendLine($"ItemVertex {compDraw}(ItemVertex v) => v;");
            sb.AppendLine();
            sb.AppendLine($"float4 {compLook}(ItemInput {inputParam})");
            sb.AppendLine("{");
            if (plan.CanvasParam is { } cp)
                sb.AppendLine($"    Canvas {cp} = {inputParam}.canvas;");
            var roots = new HashSet<string>(StringComparer.Ordinal);
            foreach (SplitStatement st in plan.CompositeStatements)
                roots.UnionWith(st.Identifiers);
            roots.Remove(plan.ColourVar);
            EmitSlice(sb, plan, roots, plan.AllStatements.Count, toVertex: false, exclude: [.. plan.CompositeStatements.Select(s => s.Index)]);
            sb.AppendLine($"    colour {plan.ColourVar} = {canvasMap}[group.pixel];");
            foreach (SplitStatement st in plan.CompositeStatements)
                sb.AppendLine($"    {st.Text}");
            sb.AppendLine("}");
            sb.AppendLine();
        }

        string target = canvasMap ?? "frame";
        sb.AppendLine("void graph()");
        sb.AppendLine("{");
        foreach (string draw in drawNames)
            sb.AppendLine($"    {draw}({target});");
        if (compDraw is not null)
            sb.AppendLine($"    {compDraw}(frame);");
        sb.Append('}');
        return sb.ToString();
    }

    private static void EmitSlice(StringBuilder sb, PaintSplitPlan plan, HashSet<string> roots, int beforeIndex,
        bool toVertex, HashSet<int>? exclude = null)
    {
        var needed = new HashSet<string>(roots, StringComparer.Ordinal);
        needed.Remove(plan.ColourVar);
        var chosen = new List<SplitStatement>();
        for (int i = Math.Min(beforeIndex, plan.AllStatements.Count) - 1; i >= 0; i--)
        {
            SplitStatement st = plan.AllStatements[i];
            if (exclude is not null && exclude.Contains(st.Index))
                continue;
            if (st.DeclaredName is { } name && name != plan.ColourVar && needed.Contains(name))
            {
                if (toVertex && plan.PixelDependent.Contains(name))
                    continue;
                chosen.Add(st);
                needed.UnionWith(st.Identifiers);
            }
            else if (!toVertex && MutateCall().Match(st.Text) is { Success: true } mut && needed.Contains(mut.Groups[1].Value))
            {
                chosen.Add(st);
                needed.UnionWith(st.Identifiers);
            }
        }

        chosen.Reverse();
        foreach (SplitStatement st in chosen)
            sb.AppendLine($"    {(toVertex ? ToVertex(st.Text, plan) : ToFragment(st.Text, plan))}");
    }

    private static HashSet<string> IdentSet(string text) => [.. Ident().Matches(text).Select(m => m.Value)];

    private static HashSet<string> BoundIds(EmitterBound bound) => bound switch
    {
        BoxBound b => [.. IdentSet(b.Centre), .. IdentSet(b.HalfSize)],
        RotatedBoxBound r => [.. IdentSet(r.Centre), .. IdentSet(r.HalfSize), .. IdentSet(r.Angle)],
        _ => [],
    };

    private static string ToVertex(string expr, PaintSplitPlan plan)
    {
        string result = expr;
        if (plan.InputParam is { } ip)
            result = Regex.Replace(result, $@"\b{Regex.Escape(ip)}\s*\.\s*canvas\s*\.\s*size\b", "v.rest.size");
        if (plan.CanvasParam is { } cp)
            result = Regex.Replace(result, $@"\b{Regex.Escape(cp)}\s*\.\s*size\b", "v.rest.size");
        return result;
    }

    private static string ToFragment(string expr, PaintSplitPlan plan) =>
        plan.InputParam is { } ip ? Regex.Replace(expr, $@"\b{Regex.Escape(ip)}\s*\.\s*canvas\b", $"{ip}.rest") : expr;
}
