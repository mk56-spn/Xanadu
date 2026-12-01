using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// Emits idiomatic Xanadu Slang render-graph code from a <see cref="SplitPlan"/>: an HDR <c>Image&lt;float4&gt;</c>,
/// tight <c>[Draw(..., blend: add)]</c> bounding meshes for each localized emitter, a full-quad composite draw onto
/// <c>frame</c>, and the <c>void graph()</c> schedule.
/// </summary>
internal static partial class SlangMeshSplitCodegen
{
    [GeneratedRegex(@"\b[A-Za-z_]\w*\b")]
    private static partial Regex Ident();

    public static string Emit(string source, SplitPlan plan)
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

        string lightMap = Pick("lightMap");
        bool needSegment = plan.Layers.Any(l => l.Bound is SegmentBound);
        bool needCone = plan.Layers.Any(l => l.Bound is ConeBound or StageShowBound or FanBound);
        bool needBox = plan.Layers.Any(l => l.Bound is BoxBound or StageShowBound);
        bool needRotBox = plan.Layers.Any(l => l.Bound is RotatedBoxBound);

        string segHelper = needSegment ? Pick("quadOnSegment") : "";
        string coneHelper = needCone ? Pick("quadOnCone") : "";
        string boxHelper = needBox ? Pick("quadOnBox") : "";
        string rotBoxHelper = needRotBox ? Pick("quadOnRotatedBox") : "";

        var sb = new StringBuilder();
        sb.AppendLine($"Image<float4> {lightMap};");
        sb.AppendLine();

        if (needSegment)
        {
            sb.AppendLine($$"""
                ItemVertex {{segHelper}}(ItemVertex v, float2 a, float2 b, float pad)
                {
                    float2 ba = b - a;
                    float len = max(length(ba), 1e-3);
                    float2 dir = ba / len;
                    float2 side = float2(-dir.y, dir.x);
                    float2 pt = lerp(a - dir * pad, b + dir * pad, v.uv.x) + side * (v.uv.y * 2 - 1) * pad;
                    v.position = v.rest.pixelAt(pt / v.rest.size + 0.5);
                    return v;
                }
                """);
            sb.AppendLine();
        }

        if (needCone)
        {
            sb.AppendLine($$"""
                ItemVertex {{coneHelper}}(ItemVertex v, float2 origin, float angle, float spread, float range, float backPad)
                {
                    float2 dir = float2(cos(angle), sin(angle));
                    float2 side = float2(-dir.y, dir.x);
                    float along = lerp(-backPad, range + 16, v.uv.x);
                    float halfW = (max(along, 0.0) * tan(clamp(spread, 0.01, 1.35)) + 5.0) * 1.65 + backPad;
                    float2 pt = origin + dir * along + side * (v.uv.y * 2 - 1) * halfW;
                    v.position = v.rest.pixelAt(pt / v.rest.size + 0.5);
                    return v;
                }
                """);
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
        string inputParam = plan.InputParam ?? "i";

        foreach (SplitLayer layer in plan.Layers)
        {
            string drawFn = Pick(layer.Name + "Mesh");
            string lookFn = Pick(layer.Name + "Look");
            drawNames.Add(drawFn);

            if (layer.Bound is StageShowBound stageShow && layer.Decomposed is not null)
            {
                EmitStageShow(sb, plan, layer, stageShow, drawFn, lookFn, coneHelper, boxHelper);
                continue;
            }

            if (layer.Bound is FanBound fan && layer.Decomposed is not null)
            {
                EmitFan(sb, plan, layer, fan, drawFn, lookFn, coneHelper);
                continue;
            }

            // Standard single-quad localized (or full-quad fallback) draw.
            sb.AppendLine($"[Draw(shade: {lookFn}, blend: add)]");
            if (layer.Bound is FullQuadBound)
            {
                sb.AppendLine($"ItemVertex {drawFn}(ItemVertex v) => v;");
            }
            else
            {
                sb.AppendLine($"ItemVertex {drawFn}(ItemVertex v)");
                sb.AppendLine("{");
                EmitUniformSlice(sb, plan, BoundIds(layer.Bound), toVertex: true);
                switch (layer.Bound)
                {
                    case SegmentBound s:
                        sb.AppendLine($"    return {segHelper}(v, {ToVertex(s.A, plan)}, {ToVertex(s.B, plan)}, {ToVertex(s.Pad, plan)});");
                        break;
                    case ConeBound c:
                        sb.AppendLine($"    return {coneHelper}(v, {ToVertex(c.Origin, plan)}, {ToVertex(c.Angle, plan)}, {ToVertex(c.Spread, plan)}, {ToVertex(c.Range, plan)}, {ToVertex(c.BackPad, plan)});");
                        break;
                    case BoxBound b:
                        sb.AppendLine($"    return {boxHelper}(v, {ToVertex(b.Centre, plan)}, {ToVertex(b.HalfSize, plan)});");
                        break;
                    case RotatedBoxBound r:
                        sb.AppendLine($"    return {rotBoxHelper}(v, {ToVertex(r.Centre, plan)}, {ToVertex(r.HalfSize, plan)}, {ToVertex(r.Angle, plan)});");
                        break;
                }
                sb.AppendLine("}");
            }

            sb.AppendLine();
            sb.AppendLine($"float4 {lookFn}(ItemInput {inputParam})");
            sb.AppendLine("{");
            if (plan.CanvasParam is { } cp)
                sb.AppendLine($"    Canvas {cp} = {inputParam}.rest;");
            var fragRoots = new HashSet<string>(Ident().Matches(layer.Expression).Select(m => m.Value), StringComparer.Ordinal);
            foreach (SplitStatement h in layer.LocalHelpers)
                fragRoots.UnionWith(h.Identifiers);
            EmitFragmentSlice(sb, plan, fragRoots, excludeIndices: [.. layer.LocalHelpers.Select(h => h.Index)]);
            foreach (SplitStatement h in layer.LocalHelpers)
                sb.AppendLine($"    {ToFragment(h.Text, plan)}");
            EmitEnergyReturn(sb, plan.AccumulatorType, ToFragment(layer.Expression, plan));
            sb.AppendLine("}");
            sb.AppendLine();
        }

        // Final composite pass onto frame.
        string compositeDraw = Pick("composite");
        string compositeLook = Pick("compositeLook");
        sb.AppendLine($"[Draw(shade: {compositeLook})]");
        sb.AppendLine($"ItemVertex {compositeDraw}(ItemVertex v) => v;");
        sb.AppendLine();
        sb.AppendLine($"float4 {compositeLook}(ItemInput {inputParam})");
        sb.AppendLine("{");
        if (plan.CanvasParam is { } canvasParam)
            sb.AppendLine($"    Canvas {canvasParam} = {inputParam}.canvas;");
        var compRoots = new HashSet<string>(StringComparer.Ordinal);
        foreach (SplitStatement st in plan.CompositeStatements)
            compRoots.UnionWith(st.Identifiers);
        compRoots.Remove(plan.AccumulatorName);
        EmitCompositeSlice(sb, plan, compRoots);
        string swizzle = plan.AccumulatorType == "float" ? "r" : "rgb";
        sb.AppendLine($"    {plan.AccumulatorType} {plan.AccumulatorName} = {lightMap}[group.pixel].{swizzle};");
        foreach (SplitStatement st in plan.CompositeStatements)
            sb.AppendLine($"    {st.Text}");
        sb.AppendLine("}");
        sb.AppendLine();

        // Graph schedule.
        sb.AppendLine("void graph()");
        sb.AppendLine("{");
        foreach (string draw in drawNames)
            sb.AppendLine($"    {draw}({lightMap});");
        sb.AppendLine($"    {compositeDraw}(frame);");
        sb.Append('}');

        return sb.ToString();
    }

    private static void EmitStageShow(StringBuilder sb, SplitPlan plan, SplitLayer layer, StageShowBound s,
        string drawFn, string lookFn, string coneHelper, string boxHelper)
    {
        string inputParam = plan.InputParam ?? "i";
        sb.AppendLine($"[Draw(shade: {lookFn}, blend: add, copies: 6)]");
        sb.AppendLine($"ItemVertex {drawFn}(ItemVertex v)");
        sb.AppendLine("{");
        EmitUniformSlice(sb, plan, BoundIds(s), toVertex: true);
        sb.AppendLine($"    float2 _size = {ToVertex(s.Size, plan)};");
        sb.AppendLine("    float2 _topLeft = float2(-_size.x * 0.42, -_size.y * 0.48);");
        sb.AppendLine("    float2 _topRight = float2(_size.x * 0.42, -_size.y * 0.48);");
        sb.AppendLine("    float _reach = max(_size.x, _size.y) * 1.15;");
        sb.AppendLine($"    float _spd = {ToVertex(s.Speed, plan)};");
        sb.AppendLine("    switch (copy)");
        sb.AppendLine("    {");
        sb.AppendLine($"        case 0: return {coneHelper}(v, _topLeft, 1.05 + sin(time * 0.85 * _spd + 0.1 * TAU) * 0.42, 0.14, _reach, 16);");
        sb.AppendLine($"        case 1: return {coneHelper}(v, _topLeft, 1.32 + sin(time * 1.15 * _spd + 0.6 * TAU) * 0.35, 0.08, _reach, 16);");
        sb.AppendLine($"        case 2: return {coneHelper}(v, _topRight, PI - 1.05 + sin(time * 0.85 * _spd + 0.4 * TAU) * 0.42, 0.14, _reach, 16);");
        sb.AppendLine($"        case 3: return {coneHelper}(v, _topRight, PI - 1.32 + sin(time * 1.15 * _spd + 0.9 * TAU) * 0.35, 0.08, _reach, 16);");
        sb.AppendLine($"        case 4: return {boxHelper}(v, _topLeft, float2(260));");
        sb.AppendLine($"        default: return {boxHelper}(v, _topRight, float2(260));");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        sb.AppendLine();

        sb.AppendLine($"float4 {lookFn}(ItemInput {inputParam})");
        sb.AppendLine("{");
        if (plan.CanvasParam is { } cp)
            sb.AppendLine($"    Canvas {cp} = {inputParam}.rest;");
        string wrapped = ToFragment(layer.Expression.Replace(layer.Decomposed!.FullCall, "_part", StringComparison.Ordinal), plan);
        var fragRoots = BoundIds(s);
        foreach (Match m in Ident().Matches(wrapped))
            fragRoots.Add(m.Value);
        EmitFragmentSlice(sb, plan, fragRoots, []);
        sb.AppendLine($"    float2 _p = {inputParam}.rest.centred;");
        sb.AppendLine($"    float2 _size = {ToFragment(s.Size, plan)};");
        sb.AppendLine("    float2 _topLeft = float2(-_size.x * 0.42, -_size.y * 0.48);");
        sb.AppendLine("    float2 _topRight = float2(_size.x * 0.42, -_size.y * 0.48);");
        sb.AppendLine("    float _reach = max(_size.x, _size.y) * 1.15;");
        sb.AppendLine($"    float _spd = {ToFragment(s.Speed, plan)};");
        sb.AppendLine($"    colour _lTint = {ToFragment(s.LeftTint, plan)};");
        sb.AppendLine($"    colour _rTint = {ToFragment(s.RightTint, plan)};");
        sb.AppendLine("    float3 _part = float3(0);");
        sb.AppendLine("    switch (copy)");
        sb.AppendLine("    {");
        sb.AppendLine("        case 0: _part = colours.toLinear(_lTint.rgb) * beams.sweep(_p, _topLeft, 1.05, 0.42, 0.85 * _spd, 0.14, _reach, 0.1) * 0.85; break;");
        sb.AppendLine("        case 1: _part = colours.toLinear(_lTint.rgb) * beams.sweep(_p, _topLeft, 1.32, 0.35, 1.15 * _spd, 0.08, _reach, 0.6) * 0.65; break;");
        sb.AppendLine("        case 2: _part = colours.toLinear(_rTint.rgb) * beams.sweep(_p, _topRight, PI - 1.05, 0.42, 0.85 * _spd, 0.14, _reach, 0.4) * 0.85; break;");
        sb.AppendLine("        case 3: _part = colours.toLinear(_rTint.rgb) * beams.sweep(_p, _topRight, PI - 1.32, 0.35, 1.15 * _spd, 0.08, _reach, 0.9) * 0.65; break;");
        sb.AppendLine("        case 4: { float _l = flare.core(_p - _topLeft, 16.0) * 1.5 + flare.glow(_p - _topLeft, 65.0, 1.7) * 0.4; _part = flare.hotTint(_l, _lTint, 0.85) * _l; } break;");
        sb.AppendLine("        default: { float _r = flare.core(_p - _topRight, 16.0) * 1.5 + flare.glow(_p - _topRight, 65.0, 1.7) * 0.4; _part = flare.hotTint(_r, _rTint, 0.85) * _r; } break;");
        sb.AppendLine("    }");
        EmitEnergyReturn(sb, plan.AccumulatorType, wrapped);
        sb.AppendLine("}");
        sb.AppendLine();
    }

    private static void EmitFan(StringBuilder sb, SplitPlan plan, SplitLayer layer, FanBound f,
        string drawFn, string lookFn, string coneHelper)
    {
        string inputParam = plan.InputParam ?? "i";
        int copies = f.MeshCount;
        sb.AppendLine($"[Draw(shade: {lookFn}, blend: add, copies: {copies})]");
        sb.AppendLine($"ItemVertex {drawFn}(ItemVertex v)");
        sb.AppendLine("{");
        EmitUniformSlice(sb, plan, BoundIds(f), toVertex: true);
        sb.AppendLine($"    int _n = clamp(int({ToVertex(f.Count, plan)}), 1, 9);");
        sb.AppendLine("    if (int(copy) >= _n) { v.position = v.rest.position; return v; }");
        sb.AppendLine($"    float _sway = sin(time * ({ToVertex(f.Speed, plan)})) * 0.25;");
        sb.AppendLine("    float _frac = _n > 1 ? float(copy) / float(_n - 1) - 0.5 : 0.0;");
        sb.AppendLine($"    float _angle = ({ToVertex(f.BaseAngle, plan)}) + _frac * ({ToVertex(f.FanArc, plan)}) + _sway * (0.6 + 0.4 * abs(_frac));");
        sb.AppendLine($"    return {coneHelper}(v, {ToVertex(f.Origin, plan)}, _angle, {ToVertex(f.Spread, plan)}, {ToVertex(f.Range, plan)}, 16);");
        sb.AppendLine("}");
        sb.AppendLine();

        sb.AppendLine($"float4 {lookFn}(ItemInput {inputParam})");
        sb.AppendLine("{");
        if (plan.CanvasParam is { } cp)
            sb.AppendLine($"    Canvas {cp} = {inputParam}.rest;");
        var fragRoots = new HashSet<string>(Ident().Matches(layer.Expression).Select(m => m.Value), StringComparer.Ordinal);
        EmitFragmentSlice(sb, plan, fragRoots, []);
        sb.AppendLine($"    int _n = clamp(int({ToFragment(f.Count, plan)}), 1, 9);");
        sb.AppendLine("    if (int(copy) >= _n) return float4(0);");
        sb.AppendLine($"    float _sway = sin(time * ({ToFragment(f.Speed, plan)})) * 0.25;");
        sb.AppendLine("    float _frac = _n > 1 ? float(copy) / float(_n - 1) - 0.5 : 0.0;");
        sb.AppendLine($"    float _angle = ({ToFragment(f.BaseAngle, plan)}) + _frac * ({ToFragment(f.FanArc, plan)}) + _sway * (0.6 + 0.4 * abs(_frac));");
        sb.AppendLine($"    float _part = beams.spotlight({inputParam}.rest.centred, {ToFragment(f.Origin, plan)}, _angle, {ToFragment(f.Spread, plan)}, {ToFragment(f.Range, plan)}, 0.35, 0.3, float(copy) * 3.1);");
        string wrapped = ToFragment(layer.Expression.Replace(layer.Decomposed!.FullCall, "_part", StringComparison.Ordinal), plan);
        EmitEnergyReturn(sb, plan.AccumulatorType, wrapped);
        sb.AppendLine("}");
        sb.AppendLine();
    }

    private static void EmitEnergyReturn(StringBuilder sb, string accType, string expr)
    {
        if (accType == "float")
        {
            sb.AppendLine($"    float _e = {expr};");
            sb.AppendLine("    return _e > 0.0005 ? float4(_e, _e, _e, 1) : float4(0);");
        }
        else
        {
            sb.AppendLine($"    float3 _e = {expr};");
            sb.AppendLine("    return any(_e > 0.0005) ? float4(_e, 1) : float4(0);");
        }
    }

    private static void EmitUniformSlice(StringBuilder sb, SplitPlan plan, HashSet<string> roots, bool toVertex)
    {
        List<SplitStatement> slice = SliceDeclarations(plan, roots, allowPixel: false, exclude: []);
        foreach (SplitStatement st in slice)
            sb.AppendLine($"    {(toVertex ? ToVertex(st.Text, plan) : st.Text)}");
    }

    private static void EmitFragmentSlice(StringBuilder sb, SplitPlan plan, HashSet<string> roots, HashSet<int> excludeIndices)
    {
        List<SplitStatement> slice = SliceDeclarations(plan, roots, allowPixel: true, exclude: excludeIndices);
        foreach (SplitStatement st in slice)
            sb.AppendLine($"    {ToFragment(st.Text, plan)}");
    }

    private static void EmitCompositeSlice(StringBuilder sb, SplitPlan plan, HashSet<string> roots)
    {
        var compIndices = new HashSet<int>(plan.CompositeStatements.Select(s => s.Index));
        List<SplitStatement> slice = SliceDeclarations(plan, roots, allowPixel: true, exclude: compIndices);
        foreach (SplitStatement st in slice)
            sb.AppendLine($"    {st.Text}");
    }

    private static List<SplitStatement> SliceDeclarations(SplitPlan plan, HashSet<string> roots, bool allowPixel, HashSet<int> exclude)
    {
        var needed = new HashSet<string>(roots, StringComparer.Ordinal);
        needed.Remove(plan.AccumulatorName);
        var chosen = new List<SplitStatement>();
        for (int i = plan.AllStatements.Count - 1; i >= 0; i--)
        {
            SplitStatement st = plan.AllStatements[i];
            if (exclude.Contains(st.Index) || st.DeclaredName is not { } name || name == plan.AccumulatorName)
                continue;
            if (!allowPixel && plan.PixelDependent.Contains(name))
                continue;
            if (needed.Contains(name))
            {
                chosen.Add(st);
                needed.UnionWith(st.Identifiers);
            }
        }

        chosen.Reverse();
        return chosen;
    }

    private static HashSet<string> BoundIds(EmitterBound bound)
    {
        IEnumerable<string> exprs = bound switch
        {
            SegmentBound s => [s.A, s.B, s.Pad],
            ConeBound c => [c.Origin, c.Angle, c.Spread, c.Range, c.BackPad],
            BoxBound b => [b.Centre, b.HalfSize],
            RotatedBoxBound r => [r.Centre, r.HalfSize, r.Angle],
            StageShowBound s => [s.Size, s.LeftTint, s.RightTint, s.Speed],
            FanBound f => [f.Origin, f.Count, f.BaseAngle, f.FanArc, f.Spread, f.Range, f.Speed],
            _ => [],
        };
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (string e in exprs)
            foreach (Match m in Ident().Matches(e))
                ids.Add(m.Value);
        return ids;
    }

    private static string ToVertex(string expr, SplitPlan plan)
    {
        string result = expr;
        if (plan.InputParam is { } ip)
            result = Regex.Replace(result, $@"\b{Regex.Escape(ip)}\s*\.\s*canvas\s*\.\s*size\b", "v.rest.size");
        if (plan.CanvasParam is { } cp)
            result = Regex.Replace(result, $@"\b{Regex.Escape(cp)}\s*\.\s*size\b", "v.rest.size");
        return result;
    }

    private static string ToFragment(string expr, SplitPlan plan)
    {
        string result = expr;
        if (plan.InputParam is { } ip)
            result = Regex.Replace(result, $@"\b{Regex.Escape(ip)}\s*\.\s*canvas\b", $"{ip}.rest");
        return result;
    }
}
