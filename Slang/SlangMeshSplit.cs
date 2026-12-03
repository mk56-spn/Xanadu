using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>One additive light layer that becomes its own <c>[Draw(..., blend: add)]</c> mesh.</summary>
internal sealed record SplitLayer(
    string Name,
    string Expression,
    EmitterBound Bound,
    RecognizedEmitter? Decomposed,
    List<SplitStatement> LocalHelpers,
    float Cost);

/// <summary>Full-quad fallback bound when an additive layer can't be bounded tightly.</summary>
internal sealed record FullQuadBound : EmitterBound;

/// <summary>A complete analysis of a <c>shade(...)</c> function that can be split into localized meshes.</summary>
internal sealed record SplitPlan(
    int ShadeLine,
    int ShadeColumn,
    int ShadeStartLine,
    int ShadeEndLine,
    int ShadeEndColumn,
    string? InputParam,
    string? CanvasParam,
    string AccumulatorName,
    string AccumulatorType,
    List<SplitStatement> AllStatements,
    HashSet<string> PixelDependent,
    List<SplitLayer> Layers,
    List<SplitStatement> CompositeStatements,
    float TotalCost,
    int MeshCount);

/// <summary>
/// Detects full-screen <c>shade(...)</c> shaders that accumulate localized <c>beams.*</c> / <c>flare.*</c> light
/// emitters across every pixel, and produces a <see cref="SplitPlan"/> to rewrite them into a render graph of
/// tight <c>[Draw(..., blend: add)]</c> meshes into an HDR <c>Image&lt;float4&gt;</c> plus a final composite pass.
/// </summary>
public static partial class SlangMeshSplit
{
    /// <summary>Minimum localized emitter cost per pixel before suggesting a mesh split.</summary>
    public const float MinSplitCost = 12f;

    [GeneratedRegex(@"\b(?:void\s+(?:graph|build)\s*\(|\[\s*(?:Draw|MeshDraw|Pixels|Pass)\b)")]
    private static partial Regex HasGraph();

    [GeneratedRegex(@"\bfloat4\s+shade\s*\(([^)]*)\)\s*\{")]
    private static partial Regex ShadeHeader();

    [GeneratedRegex(@"\b(ItemInput|Canvas)\s+([A-Za-z_]\w*)")]
    private static partial Regex ShadeParam();

    [GeneratedRegex(@"\b[A-Za-z_]\w*\b")]
    private static partial Regex Ident();

    [GeneratedRegex(@"^\s*(?:0(?:\.0*)?|float[234]?\s*\(\s*0(?:\.0*)?\s*\))\s*$")]
    private static partial Regex ZeroExpr();

    /// <summary>Returns an XS011 suggestion problem when <paramref name="source"/> can be split into localized meshes.</summary>
    public static IEnumerable<SlangProblem> Check(string source, IReadOnlyDictionary<string, float>? costs = null)
    {
        if (Analyze(source, costs) is { } split)
        {
            string noun = split.Layers.Count == 1 ? "layer" : "layers";
            yield return new SlangProblem(
                split.ShadeLine, split.ShadeColumn,
                $"XS011 · {split.Layers.Count} localized light {noun} (~{split.TotalCost:0} work/px) run on every pixel; split into {split.MeshCount} meshes to lower cost?",
                SlangSeverity.Warning, Rule: SlangRule.SplitToMeshes);
            yield break;
        }

        if (SlangPaintSplit.Analyze(source, costs) is { } paint)
        {
            yield return new SlangProblem(
                paint.ShadeLine, paint.ShadeColumn,
                $"XS011 · {paint.Layers.Count} localized SDF layers (~{paint.TotalCost:0} work/px) run on every pixel; split into {paint.MeshCount} meshes to lower cost?",
                SlangSeverity.Warning, Rule: SlangRule.SplitToMeshes);
        }
    }

    /// <summary>Analyzes <paramref name="source"/> and returns a <see cref="SplitPlan"/> if it should be split, else null.</summary>
    internal static SplitPlan? Analyze(string source, IReadOnlyDictionary<string, float>? costs = null)
    {
        string blanked = SlangShadeParser.BlankComments(source);
        if (HasGraph().IsMatch(blanked))
            return null;

        Match shade = ShadeHeader().Match(blanked);
        if (!shade.Success)
            return null;

        int bodyStart = shade.Index + shade.Length;
        int bodyEnd = SlangShadeParser.MatchingBrace(blanked, bodyStart - 1);
        if (bodyEnd < 0)
            return null;

        string? inputParam = null, canvasParam = null;
        foreach (Match p in ShadeParam().Matches(shade.Groups[1].Value))
        {
            if (p.Groups[1].Value == "ItemInput")
                inputParam = p.Groups[2].Value;
            else if (p.Groups[1].Value == "Canvas")
                canvasParam = p.Groups[2].Value;
        }

        if (inputParam is null && canvasParam is null)
            return null;

        List<SplitStatement> statements = SlangShadeParser.ParseStatements(source, blanked, bodyStart, bodyEnd);
        if (statements.Count < 2)
            return null;

        var pixelVars = new HashSet<string>(StringComparer.Ordinal);
        var origins = new Dictionary<string, string>(StringComparer.Ordinal);
        var centredVars = new HashSet<string>(StringComparer.Ordinal);
        string centredPattern = BuildCentredPattern(inputParam, canvasParam);
        string pixelReadPattern = BuildPixelReadPattern(inputParam, canvasParam);

        foreach (SplitStatement st in statements)
        {
            bool readsPixel = Regex.IsMatch(st.Text, pixelReadPattern) || st.Identifiers.Any(pixelVars.Contains);
            if (st.DeclaredName is { } name)
            {
                if (st.Rhs is { } rhs && Regex.IsMatch(rhs.Trim(), $"^{centredPattern}$"))
                {
                    centredVars.Add(name);
                    origins[name] = "float2(0)";
                    pixelVars.Add(name);
                }
                else if (st.Rhs is { } rhs2 && TryExtractOffset(rhs2, centredVars, centredPattern, pixelVars, out string? origin))
                {
                    origins[name] = origin!;
                    pixelVars.Add(name);
                }
                else if (readsPixel)
                {
                    pixelVars.Add(name);
                }
            }
            else if (st.AssignedName is { } assigned && readsPixel)
            {
                pixelVars.Add(assigned);
            }
        }

        if (FindAccumulator(statements) is not var (accName, accType, accDeclIdx, lastAddIdx))
            return null;

        for (int k = accDeclIdx; k <= lastAddIdx; k++)
            if (statements[k].IsControlFlow && statements[k].Identifiers.Contains(accName))
                return null;

        string? CentreOf(string arg)
        {
            string trimmed = arg.Trim();
            if (origins.TryGetValue(trimmed, out string? known))
                return known;
            if (Regex.IsMatch(trimmed, $"^{centredPattern}$"))
                return "float2(0)";
            return TryExtractOffset(trimmed, centredVars, centredPattern, pixelVars, out string? offset) ? offset : null;
        }

        bool BoundIsUniform(EmitterBound bound) => BoundExpressions(bound).All(expr => !UsesPixel(expr, pixelVars, pixelReadPattern));

        var layers = new List<SplitLayer>();
        var pendingPixelHelpers = new List<SplitStatement>();
        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        int localizedLayers = 0, multiCopyLayers = 0, meshCount = 0;
        float localizedCost = 0;

        for (int k = accDeclIdx; k <= lastAddIdx; k++)
        {
            SplitStatement st = statements[k];
            bool isInit = k == accDeclIdx && st.DeclaredName == accName;
            bool isAdd = st.AssignedName == accName && st.AssignOp == "+=";

            if (!isInit && !isAdd)
            {
                if (st.AssignedName == accName)
                    return null;
                if (st.DeclaredName is { } d && pixelVars.Contains(d))
                    pendingPixelHelpers.Add(st);
                continue;
            }

            string rhs = st.Rhs!.Trim();
            if (isInit && ZeroExpr().IsMatch(rhs))
            {
                pendingPixelHelpers.Clear();
                continue;
            }

            List<SplitStatement> helpers = SliceHelpers(pendingPixelHelpers, st.Identifiers);
            pendingPixelHelpers.Clear();

            var emitters = new List<RecognizedEmitter>();
            foreach (SplitStatement h in helpers)
                emitters.AddRange(SlangMeshEmitters.Find(h.Text, CentreOf, costs));
            emitters.AddRange(SlangMeshEmitters.Find(rhs, CentreOf, costs));

            EmitterBound? bound = SlangMeshEmitters.Combine(emitters);
            RecognizedEmitter? decomposed = emitters.Count == 1 && emitters[0].Bound is StageShowBound or FanBound && helpers.Count == 0
                ? emitters[0]
                : null;

            if (bound is not null && BoundIsUniform(bound))
            {
                float layerCost = emitters.Sum(e => e.Cost);
                string layerName = UniqueLayerName(emitters[0].Method, usedNames);
                layers.Add(new SplitLayer(layerName, rhs, bound, decomposed, helpers, layerCost));
                localizedLayers++;
                if (bound.MeshCount > 1)
                    multiCopyLayers++;
                localizedCost += layerCost;
                meshCount += bound.MeshCount;
            }
            else
            {
                layers.Add(new SplitLayer(UniqueLayerName("layer", usedNames), rhs, new FullQuadBound(), null, helpers, 0));
                meshCount += 1;
            }
        }

        if (localizedCost < MinSplitCost || (localizedLayers < 2 && multiCopyLayers < 1))
            return null;

        List<SplitStatement> composite = statements[(lastAddIdx + 1)..];
        if (!composite.Any(s => s.Text.TrimStart().StartsWith("return", StringComparison.Ordinal)))
            return null;

        (int shadeLine, int shadeCol) = SlangShadeParser.LineCol(source, shade.Index + shade.Value.IndexOf("shade", StringComparison.Ordinal));
        (int startLine, _) = SlangShadeParser.LineCol(source, shade.Index);
        (int endLine, int endCol) = SlangShadeParser.LineCol(source, bodyEnd + 1);

        return new SplitPlan(
            shadeLine, shadeCol,
            startLine - 1, endLine - 1, endCol - 1,
            inputParam, canvasParam,
            accName, accType,
            statements, pixelVars,
            layers, composite,
            localizedCost, meshCount);
    }

    /// <summary>Generates the split multi-mesh Slang code for <paramref name="lines"/>, or null if not splittable.</summary>
    public static (SlangEdit Edit, int MeshCount)? Split(IReadOnlyList<string> lines, IReadOnlyDictionary<string, float>? costs = null)
    {
        string source = string.Join('\n', lines);
        if (Analyze(source, costs) is { } plan)
        {
            string generated = SlangMeshSplitCodegen.Emit(source, plan);
            return (new SlangEdit(plan.ShadeStartLine, 0, plan.ShadeEndColumn, generated, plan.ShadeEndLine), plan.MeshCount);
        }

        if (SlangPaintSplit.Analyze(source, costs) is { } paint)
        {
            string generated = SlangPaintSplit.Emit(source, paint);
            return (new SlangEdit(paint.ShadeStartLine, 0, paint.ShadeEndColumn, generated, paint.ShadeEndLine), paint.MeshCount);
        }

        return null;
    }

    private static (string Name, string Type, int DeclIdx, int LastAddIdx)? FindAccumulator(List<SplitStatement> statements)
    {
        (string Name, string Type, int DeclIdx, int LastAddIdx)? best = null;
        int bestCount = 0;
        for (int i = 0; i < statements.Count; i++)
        {
            SplitStatement st = statements[i];
            if (st.DeclaredType is not ("float3" or "float") || st.DeclaredName is not { } name || st.Rhs is null)
                continue;

            int adds = ZeroExpr().IsMatch(st.Rhs) ? 0 : 1;
            int last = i;
            for (int j = i + 1; j < statements.Count; j++)
            {
                if (statements[j].AssignedName == name && statements[j].AssignOp == "+=")
                {
                    adds++;
                    last = j;
                }
            }

            bool hasPreset = SlangMeshEmitters.Find(st.Rhs, _ => "float2(0)", null).Any(e => e.Bound.MeshCount > 1);
            if ((adds >= 2 || (adds == 1 && hasPreset)) && adds > bestCount)
            {
                bestCount = adds;
                best = (name, st.DeclaredType, i, last);
            }
        }

        return best;
    }

    private static List<SplitStatement> SliceHelpers(List<SplitStatement> pending, HashSet<string> roots)
    {
        var needed = new HashSet<string>(roots, StringComparer.Ordinal);
        var chosen = new List<SplitStatement>();
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            SplitStatement st = pending[i];
            if (st.DeclaredName is { } name && needed.Contains(name))
            {
                chosen.Add(st);
                needed.UnionWith(st.Identifiers);
            }
        }

        chosen.Reverse();
        return chosen;
    }

    private static bool TryExtractOffset(string rhs, HashSet<string> centredVars, string centredPattern, HashSet<string> pixelVars, out string? origin)
    {
        origin = null;
        string trimmed = rhs.Trim();
        int depth = 0;
        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (c is '(' or '[' or '{')
                depth++;
            else if (c is ')' or ']' or '}')
                depth--;
            else if (depth == 0 && (c == '-' || c == '+') && i > 0)
            {
                string left = trimmed[..i].Trim();
                string right = trimmed[(i + 1)..].Trim();
                bool leftIsCentred = centredVars.Contains(left) || Regex.IsMatch(left, $"^{centredPattern}$");
                if (leftIsCentred && right.Length > 0 && !Ident().Matches(right).Any(m => pixelVars.Contains(m.Value)))
                {
                    origin = c == '-' ? right : $"-({right})";
                    return true;
                }
            }
        }

        return false;
    }

    private static IEnumerable<string> BoundExpressions(EmitterBound bound) => bound switch
    {
        SegmentBound s => [s.A, s.B, s.Pad],
        ConeBound c => [c.Origin, c.Angle, c.Spread, c.Range, c.BackPad],
        BoxBound b => [b.Centre, b.HalfSize],
        RotatedBoxBound r => [r.Centre, r.HalfSize, r.Angle],
        StageShowBound s => [s.Size, s.LeftTint, s.RightTint, s.Speed],
        FanBound f => [f.Origin, f.Count, f.BaseAngle, f.FanArc, f.Spread, f.Range, f.Speed],
        _ => [],
    };

    private static bool UsesPixel(string expr, HashSet<string> pixelVars, string pixelReadPattern) =>
        Regex.IsMatch(expr, pixelReadPattern) || Ident().Matches(expr).Any(m => pixelVars.Contains(m.Value));

    private static string BuildCentredPattern(string? inputParam, string? canvasParam)
    {
        var parts = new List<string>();
        if (inputParam is not null)
            parts.Add($@"\b{Regex.Escape(inputParam)}\s*\.\s*canvas\s*\.\s*centred\b");
        if (canvasParam is not null)
            parts.Add($@"\b{Regex.Escape(canvasParam)}\s*\.\s*centred\b");
        return "(?:" + string.Join('|', parts) + ")";
    }

    private static string BuildPixelReadPattern(string? inputParam, string? canvasParam)
    {
        var parts = new List<string>();
        if (inputParam is not null)
            parts.Add($@"\b{Regex.Escape(inputParam)}\s*\.\s*(?:canvas\s*\.\s*centred|uv|pixel|local|screenUv)\b");
        if (canvasParam is not null)
            parts.Add($@"\b{Regex.Escape(canvasParam)}\s*\.\s*centred\b");
        return "(?:" + string.Join('|', parts) + ")";
    }

    private static string UniqueLayerName(string baseName, HashSet<string> used)
    {
        string clean = char.ToLowerInvariant(baseName[0]) + baseName[1..];
        if (used.Add(clean))
            return clean;
        for (int n = 2; ; n++)
            if (used.Add(clean + n))
                return clean + n;
    }
}
