using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// A draggable literal or tuned uniform inside a worked-out argument expression (<c>size * 2</c>,
/// <c>base + float2(0, 40)</c>): where in the code it sits (or which uniform it is), its current value,
/// a short description for hover (<c>drags 40 in base + float2(0, 40)</c>), and a numerical solver that
/// finds the target value producing a desired expression output.
/// </summary>
public sealed record ExpressionTarget(int Start, int End, float[] Value, string? Uniform, string Label, Func<float[], float[]?> Solve);

/// <summary>
/// Picks the literal or tuned uniform a drag should edit inside a worked-out argument expression
/// and solves for its value numerically with finite-difference Newton-Raphson (Docs/shader-ide.md K3).
/// </summary>
internal static partial class SlangExpressionTarget
{
    [GeneratedRegex(@"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?[fF]?")]
    private static partial Regex NumberToken();

    [GeneratedRegex(@"float2\s*\(([^()]*)\)")]
    private static partial Regex Float2Token();

    [GeneratedRegex(@"\b([A-Za-z_]\w*)\b")]
    private static partial Regex Identifier();

    /// <summary>
    /// Finds the best draggable target inside a worked-out expression <paramref name="expr"/> at <paramref name="exprStart"/>
    /// (additive literal term first, else a referenced local literal or tuned uniform, else the last inline literal).
    /// </summary>
    public static ExpressionTarget? Find(string expr, int exprStart, float[] currentValue,
        List<SlangExpressionEval.LocalBinding> locals, Func<string, float[]?> values)
    {
        Func<string, float[]?> baseLookup = SlangExpressionEval.Lookup(locals, exprStart, values);

        // 1. Additive literal term (e.g. `base + float2(0, 40)` or `r + 10`): drags the added literal.
        if (FindAdditiveLiteral(expr, baseLookup) is { } additive)
            return BuildInlineTarget(expr, exprStart, additive.RelStart, additive.RelEnd, additive.Value, baseLookup);

        // 2. Referenced local variable bound to a literal (e.g. `size * 2` where `float size = 40;`) or tuned uniform.
        foreach (Match id in Identifier().Matches(expr))
        {
            string name = id.Groups[1].Value;
            if (name is "float2" or "float4" or "sin" or "cos" or "tan" or "sqrt" or "abs" or "min" or "max" or "clamp")
                continue;
            SlangExpressionEval.LocalBinding? local = null;
            for (int i = locals.Count - 1; i >= 0; i--)
            {
                if (locals[i].DeclStart < exprStart && locals[i].Name == name)
                {
                    local = locals[i];
                    break;
                }
            }

            if (local is { Literal: true, Value: { } localVal })
            {
                return BuildBoundTarget(expr, name, local.ExprStart, local.ExprEnd, localVal, uniform: null,
                    $"drags {local.Text} ({name}) in {expr}", baseLookup);
            }

            if (local is null && values(name) is { } uniformVal)
            {
                return BuildBoundTarget(expr, name, exprStart + id.Index, exprStart + id.Index + id.Length, uniformVal, uniform: name,
                    $"drags {name} in {expr}", baseLookup);
            }
        }

        // 3. Last inline literal (float2 literal first for 2D expressions, else last number).
        if (currentValue.Length == 2)
        {
            MatchCollection vecs = Float2Token().Matches(expr);
            for (int i = vecs.Count - 1; i >= 0; i--)
            {
                Match m = vecs[i];
                if (SlangExpressionEval.IsLiteral(m.Value) && SlangExpressionEval.Evaluate(m.Value, baseLookup) is { Length: 2 } val)
                    return BuildInlineTarget(expr, exprStart, m.Index, m.Index + m.Length, val, baseLookup);
            }
        }

        MatchCollection nums = NumberToken().Matches(expr);
        for (int i = nums.Count - 1; i >= 0; i--)
        {
            Match m = nums[i];
            if (m.Index > 0 && (char.IsLetterOrDigit(expr[m.Index - 1]) || expr[m.Index - 1] == '_'))
                continue;
            return BuildInlineTarget(expr, exprStart, m.Index, m.Index + m.Length, [SlangExpressionEval.ParseFloat(m.Value)], baseLookup);
        }

        return null;
    }

    private static (int RelStart, int RelEnd, float[] Value)? FindAdditiveLiteral(string expr, Func<string, float[]?> lookup)
    {
        if (SlangExpressionEval.FindTopLevelOp(expr, '+', '-') is not int op || op == 0)
            return null;
        string rhsRaw = expr[(op + 1)..];
        string rhs = rhsRaw.Trim();
        int relStart = op + 1 + (rhsRaw.Length - rhsRaw.TrimStart().Length);
        return SlangExpressionEval.IsLiteral(rhs) && SlangExpressionEval.Evaluate(rhs, lookup) is { } val
            ? (relStart, relStart + rhs.Length, val)
            : null;
    }

    private static ExpressionTarget BuildInlineTarget(string expr, int exprStart, int relStart, int relEnd, float[] initial,
        Func<string, float[]?> lookup)
    {
        string litText = expr[relStart..relEnd];
        float[]? EvalAt(float[] candidate) =>
            SlangExpressionEval.Evaluate(expr[..relStart] + FormatCandidate(candidate) + expr[relEnd..], lookup);
        return new ExpressionTarget(exprStart + relStart, exprStart + relEnd, initial, null,
            $"drags {litText} in {expr}", desired => Solve(EvalAt, initial, desired));
    }

    private static ExpressionTarget BuildBoundTarget(string expr, string name, int start, int end, float[] initial,
        string? uniform, string label, Func<string, float[]?> lookup)
    {
        float[]? EvalAt(float[] candidate) =>
            SlangExpressionEval.Evaluate(expr, query => query == name ? candidate : lookup(query));
        return new ExpressionTarget(start, end, initial, uniform, label, desired => Solve(EvalAt, initial, desired));
    }

    private static float[]? Solve(Func<float[], float[]?> eval, float[] initial, float[] desired)
    {
        if (initial.Length == 1 && desired.Length == 1)
        {
            float t = initial[0];
            for (int iter = 0; iter < 8; iter++)
            {
                if (eval([t]) is not [float fx])
                    return null;
                float err = fx - desired[0];
                if (MathF.Abs(err) < 1e-4f)
                    return [t];
                float h = MathF.Max(MathF.Abs(t) * 1e-3f, 1e-3f);
                if (eval([t + h]) is not [float fp] || eval([t - h]) is not [float fm])
                    return null;
                float df = (fp - fm) / (2 * h);
                if (MathF.Abs(df) < 1e-7f)
                    return null;
                t -= err / df;
            }

            return [t];
        }

        if (initial.Length == 2 && desired.Length == 2)
        {
            float tx = initial[0], ty = initial[1];
            for (int iter = 0; iter < 8; iter++)
            {
                if (eval([tx, ty]) is not [float fx, float fy])
                    return null;
                float ex = fx - desired[0], ey = fy - desired[1];
                if (ex * ex + ey * ey < 1e-8f)
                    return [tx, ty];
                float hx = MathF.Max(MathF.Abs(tx) * 1e-3f, 1e-3f);
                float hy = MathF.Max(MathF.Abs(ty) * 1e-3f, 1e-3f);
                if (eval([tx + hx, ty]) is not [float fpx, float fpy]
                    || eval([tx - hx, ty]) is not [float fmx, float fmy]
                    || eval([tx, ty + hy]) is not [float fqx, float fqy]
                    || eval([tx, ty - hy]) is not [float fnx, float fny])
                    return null;
                float j00 = (fpx - fmx) / (2 * hx), j10 = (fpy - fmy) / (2 * hx);
                float j01 = (fqx - fnx) / (2 * hy), j11 = (fqy - fny) / (2 * hy);
                float det = j00 * j11 - j01 * j10;
                if (MathF.Abs(det) < 1e-9f)
                    return null;
                tx -= (j11 * ex - j01 * ey) / det;
                ty -= (-j10 * ex + j00 * ey) / det;
            }

            return [tx, ty];
        }

        return null;
    }

    private static string FormatCandidate(float[] value) => value.Length == 2
        ? $"float2({value[0].ToString("R", CultureInfo.InvariantCulture)}, {value[1].ToString("R", CultureInfo.InvariantCulture)})"
        : value[0].ToString("R", CultureInfo.InvariantCulture);
}
