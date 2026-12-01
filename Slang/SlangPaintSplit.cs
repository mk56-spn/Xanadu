using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>One <c>c.paint(...)</c> SDF layer that becomes its own localized <c>[Draw(..., blend: ...)]</c>.</summary>
internal sealed record PaintLayer(
    string Name,
    int StatementIndex,
    string PaintArgs,
    string BlendMode,
    EmitterBound Bound,
    float Cost);

/// <summary>Analysis of a <c>shade(...)</c> shader that paints localized SDF shapes onto a <c>colour</c>.</summary>
internal sealed record PaintSplitPlan(
    int ShadeLine,
    int ShadeColumn,
    int ShadeStartLine,
    int ShadeEndLine,
    int ShadeEndColumn,
    string? InputParam,
    string? CanvasParam,
    string ColourVar,
    int ColourDeclIndex,
    string BackdropExpr,
    bool HasBackdrop,
    List<SplitStatement> AllStatements,
    HashSet<string> PixelDependent,
    List<PaintLayer> Layers,
    List<SplitStatement> CompositeStatements,
    bool NeedsComposite,
    float TotalCost,
    int MeshCount);

/// <summary>
/// Detects single-pass SDF <c>c.paint(...)</c> shaders and produces a <see cref="PaintSplitPlan"/> to split each
/// localized shape into its own tightly-bounded <c>[Draw(..., blend: mix|add|mul)]</c>.
/// </summary>
internal static partial class SlangPaintSplit
{
    /// <summary>Minimum localized SDF shape cost per pixel before suggesting a mesh split.</summary>
    public const float MinSdfCost = 8f;

    [GeneratedRegex(@"\b(?:void\s+(?:graph|build)\s*\(|\[\s*(?:Draw|MeshDraw|Pixels|Pass)\b|steps\s*\.\s*split\s*\()")]
    private static partial Regex HasGraph();

    [GeneratedRegex(@"\bfloat4\s+shade\s*\(([^)]*)\)\s*\{")]
    private static partial Regex ShadeHeader();

    [GeneratedRegex(@"\b(ItemInput|Canvas)\s+([A-Za-z_]\w*)")]
    private static partial Regex ShadeParam();

    [GeneratedRegex(@"^([A-Za-z_]\w*)\s*\.\s*(move|rotate|scale|anchor)\s*\(")]
    private static partial Regex MutateCall();

    [GeneratedRegex(@"^([A-Za-z_]\w*)\s*\.\s*paint\s*\(")]
    private static partial Regex PaintCall();

    [GeneratedRegex(@"\b[A-Za-z_]\w*\b")]
    private static partial Regex Ident();

    [GeneratedRegex(@"^\s*(?:colours\s*\.\s*transparent|float4\s*\(\s*0(?:\.0*)?\s*\)|colour\s*\(\s*0(?:\.0*)?\s*\))\s*$")]
    private static partial Regex TransparentExpr();

    public static string Emit(string source, PaintSplitPlan plan) => SlangPaintSplitCodegen.Emit(source, plan);

    public static PaintSplitPlan? Analyze(string source, IReadOnlyDictionary<string, float>? costs = null)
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

        List<SplitStatement> statements = SlangShadeParser.ParseStatements(source, blanked, bodyStart, bodyEnd);
        if (statements.Count < 3)
            return null;

        var pixelVars = new HashSet<string>(StringComparer.Ordinal);
        var shapes = new Dictionary<string, ShapeFootprint>(StringComparer.Ordinal);
        var shapesAt = new List<Dictionary<string, ShapeFootprint>>(statements.Count);
        string pixelReadPattern = BuildPixelReadPattern(inputParam, canvasParam);

        foreach (SplitStatement st in statements)
        {
            bool readsPixel = Regex.IsMatch(st.Text, pixelReadPattern) || st.Identifiers.Any(pixelVars.Contains);
            if (st.DeclaredName is { } name)
            {
                if (st.Rhs is { } rhs && SlangShapeBounds.TryEvaluate(rhs, shapes, costs) is { } fp)
                    shapes[name] = fp;
                else if (readsPixel)
                    pixelVars.Add(name);
            }
            else if (MutateCall().Match(st.Text) is { Success: true } mut && shapes.TryGetValue(mut.Groups[1].Value, out ShapeFootprint? cur))
            {
                int open = mut.Index + mut.Length - 1;
                if (SlangMeshEmitters.SplitArgs(st.Text, open, out _) is { } args
                    && SlangShapeBounds.ApplyMutating(cur, mut.Groups[2].Value, args) is { } updated)
                    shapes[mut.Groups[1].Value] = updated;
            }
            else if (st.AssignedName is { } assigned && readsPixel)
            {
                pixelVars.Add(assigned);
            }

            shapesAt.Add(new Dictionary<string, ShapeFootprint>(shapes, StringComparer.Ordinal));
        }

        if (FindColourTarget(statements) is not var (colVar, declIdx, lastPaintIdx))
            return null;

        for (int k = declIdx; k <= lastPaintIdx; k++)
            if (statements[k].IsControlFlow && (statements[k].Identifiers.Contains(colVar) || statements[k].Text.Contains("return", StringComparison.Ordinal)))
                return null;

        bool BoundIsUniform(EmitterBound bound) => bound switch
        {
            BoxBound b => !UsesPixel(b.Centre, pixelVars, pixelReadPattern) && !UsesPixel(b.HalfSize, pixelVars, pixelReadPattern),
            RotatedBoxBound r => !UsesPixel(r.Centre, pixelVars, pixelReadPattern) && !UsesPixel(r.HalfSize, pixelVars, pixelReadPattern) && !UsesPixel(r.Angle, pixelVars, pixelReadPattern),
            _ => true,
        };

        var layers = new List<PaintLayer>();
        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        int localizedCount = 0;
        float totalCost = 0;

        for (int k = declIdx + 1; k <= lastPaintIdx; k++)
        {
            SplitStatement st = statements[k];
            if (PaintCall().Match(st.Text) is not { Success: true } paint || paint.Groups[1].Value != colVar)
            {
                if (st.AssignedName == colVar || Regex.IsMatch(st.Text, $@"^\s*{Regex.Escape(colVar)}\s*\."))
                    return null;
                continue;
            }

            int open = paint.Index + paint.Length - 1;
            List<string>? args = SlangMeshEmitters.SplitArgs(st.Text, open, out _);
            if (args is null || args.Count == 0)
                return null;

            string? hwBlend = ExtractHardwareBlend(args, out string paintArgs);
            if (hwBlend is null)
                return null;

            ShapeFootprint? fp = SlangShapeBounds.TryEvaluate(args[0], shapesAt[k], costs);
            EmitterBound? bound = fp?.ToBound();
            if (fp is not null && bound is not null && BoundIsUniform(bound))
            {
                layers.Add(new PaintLayer(UniqueName(LayerBaseName(args[0]), usedNames), k, paintArgs, hwBlend, bound, fp.Cost));
                localizedCount++;
                totalCost += fp.Cost;
            }
            else
            {
                layers.Add(new PaintLayer(UniqueName("paint", usedNames), k, paintArgs, hwBlend, new FullQuadBound(), 0));
            }
        }

        if (localizedCount < 2 || totalCost < MinSdfCost || localizedCount * 2 < layers.Count)
            return null;

        List<SplitStatement> composite = statements[(lastPaintIdx + 1)..];
        if (!composite.Any(s => s.Text.TrimStart().StartsWith("return", StringComparison.Ordinal)))
            return null;

        string backdrop = statements[declIdx].Rhs!.Trim();
        bool hasBackdrop = !TransparentExpr().IsMatch(backdrop);
        bool needsComposite = !IsSimpleReturn(composite, colVar, inputParam);

        (int shadeLine, int shadeCol) = SlangShadeParser.LineCol(source, shade.Index + shade.Value.IndexOf("shade", StringComparison.Ordinal));
        (int startLine, _) = SlangShadeParser.LineCol(source, shade.Index);
        (int endLine, int endCol) = SlangShadeParser.LineCol(source, bodyEnd + 1);

        return new PaintSplitPlan(
            shadeLine, shadeCol,
            startLine - 1, endLine - 1, endCol - 1,
            inputParam, canvasParam,
            colVar, declIdx, backdrop, hasBackdrop,
            statements, pixelVars,
            layers, composite, needsComposite,
            totalCost, layers.Count);
    }

    private static (string Name, int DeclIdx, int LastPaintIdx)? FindColourTarget(List<SplitStatement> statements)
    {
        (string Name, int DeclIdx, int LastPaintIdx)? best = null;
        int bestCount = 0;
        for (int i = 0; i < statements.Count; i++)
        {
            SplitStatement st = statements[i];
            if (st.DeclaredType is not ("colour" or "float4") || st.DeclaredName is not { } name || st.Rhs is null)
                continue;

            int paints = 0, last = i;
            for (int j = i + 1; j < statements.Count; j++)
            {
                if (PaintCall().Match(statements[j].Text) is { Success: true } p && p.Groups[1].Value == name)
                {
                    paints++;
                    last = j;
                }
            }

            if (paints >= 2 && paints > bestCount)
            {
                bestCount = paints;
                best = (name, i, last);
            }
        }

        return best;
    }

    private static string? ExtractHardwareBlend(List<string> args, out string paintArgs)
    {
        if (args.Count <= 2)
        {
            paintArgs = string.Join(", ", args);
            return "mix";
        }

        string last = args[^1].Trim();
        if (!last.StartsWith("blend.", StringComparison.Ordinal))
        {
            paintArgs = string.Join(", ", args);
            return "mix";
        }

        paintArgs = string.Join(", ", args.Take(args.Count - 1));
        return last switch
        {
            "blend.normal" => "mix",
            "blend.add" => "add",
            "blend.multiply" => "mul",
            _ => null,
        };
    }

    private static bool IsSimpleReturn(List<SplitStatement> composite, string colVar, string? inputParam)
    {
        if (composite.Count != 1)
            return false;
        string t = composite[0].Text.Trim().TrimEnd(';').Trim();
        if (!t.StartsWith("return", StringComparison.Ordinal))
            return false;
        string expr = t["return".Length..].Trim();
        if (expr == colVar)
            return true;
        if (inputParam is not null)
        {
            string ic = $@"{Regex.Escape(inputParam)}\s*\.\s*colour";
            string cv = Regex.Escape(colVar);
            return Regex.IsMatch(expr, $@"^(?:{cv}\s*\*\s*{ic}|{ic}\s*\*\s*{cv})$");
        }

        return false;
    }

    private static string BuildPixelReadPattern(string? inputParam, string? canvasParam)
    {
        var parts = new List<string>();
        if (inputParam is not null)
            parts.Add($@"\b{Regex.Escape(inputParam)}\s*\.\s*(?:canvas\s*\.\s*centred|uv|pixel|local|screenUv)\b");
        if (canvasParam is not null)
            parts.Add($@"\b{Regex.Escape(canvasParam)}\s*\.\s*centred\b");
        return parts.Count > 0 ? "(?:" + string.Join('|', parts) + ")" : "(?!)";
    }

    private static bool UsesPixel(string expr, HashSet<string> pixelVars, string pixelReadPattern) =>
        Regex.IsMatch(expr, pixelReadPattern) || Ident().Matches(expr).Any(m => pixelVars.Contains(m.Value));

    private static string LayerBaseName(string arg0)
    {
        Match m = Ident().Match(arg0);
        return m.Success ? char.ToLowerInvariant(m.Value[0]) + m.Value[1..] : "shape";
    }

    private static string UniqueName(string baseName, HashSet<string> used)
    {
        if (used.Add(baseName))
            return baseName;
        for (int n = 2; ; n++)
            if (used.Add(baseName + n))
                return baseName + n;
    }
}
