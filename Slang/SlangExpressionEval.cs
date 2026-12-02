using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// Evaluates worked-out scalar and <c>float2</c> expressions (<c>+</c>, <c>-</c>, <c>*</c>, <c>/</c>,
/// <c>float2(...)</c>, math calls via <see cref="BuildExpression"/>) and reads local <c>let</c>/<c>float</c>/<c>float2</c>
/// bindings from comment-masked Slang source.
/// </summary>
internal static partial class SlangExpressionEval
{
    public sealed record LocalBinding(string Name, int DeclStart, int ExprStart, int ExprEnd, string Text, float[]? Value, bool Literal);

    [GeneratedRegex(@"(?<![A-Za-z0-9_])(?:(?:const|static)\s+)*(?:let|float|float2)\s+([A-Za-z_]\w*)\s*=\s*([^;]+);", RegexOptions.Singleline)]
    private static partial Regex LocalDecl();

    [GeneratedRegex(@"^[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?[fF]?$")]
    private static partial Regex ExactNumber();

    [GeneratedRegex(@"^float2\s*\((.*)\)$", RegexOptions.Singleline)]
    private static partial Regex ExactFloat2();

    [GeneratedRegex(@"^[A-Za-z_]\w*$")]
    private static partial Regex ExactName();

    /// <summary>Local scalar/float2 variable bindings declared in <paramref name="code"/> (already comment-masked), in source order.</summary>
    public static List<LocalBinding> ReadLocals(string code, Func<string, float[]?> values)
    {
        List<LocalBinding> locals = [];
        foreach (Match match in LocalDecl().Matches(code))
        {
            string name = match.Groups[1].Value;
            Group expr = match.Groups[2];
            string trimmed = expr.Value.Trim();
            int lead = expr.Value.Length - expr.Value.TrimStart().Length;
            int exprStart = expr.Index + lead;
            float[]? resolved = Evaluate(trimmed, Lookup(locals, match.Index, values));
            locals.Add(new LocalBinding(name, match.Index, exprStart, exprStart + trimmed.Length, trimmed, resolved, IsLiteral(trimmed)));
        }

        return locals;
    }

    /// <summary>Looks up a name at <paramref name="at"/>: the nearest earlier local binding, else <paramref name="values"/>.</summary>
    public static Func<string, float[]?> Lookup(List<LocalBinding> locals, int at, Func<string, float[]?> values) =>
        name =>
        {
            for (int i = locals.Count - 1; i >= 0; i--)
            {
                if (locals[i].DeclStart < at && locals[i].Name == name)
                    return locals[i].Value;
            }

            return values(name);
        };

    /// <summary>Evaluates a scalar or <c>float2</c> expression with arithmetic (<c>+</c>, <c>-</c>, <c>*</c>, <c>/</c>).</summary>
    public static float[]? Evaluate(string text, Func<string, float[]?> lookup)
    {
        text = StripOuterParens(text.Trim());
        if (text.Length == 0)
            return null;

        if (ExactFloat2().Match(text) is { Success: true } vec)
        {
            List<string> parts = SplitTopLevel(vec.Groups[1].Value, ',');
            if (parts.Count == 1 && Evaluate(parts[0], lookup) is [float both])
                return [both, both];
            if (parts.Count == 2 && Evaluate(parts[0], lookup) is [float x] && Evaluate(parts[1], lookup) is [float y])
                return [x, y];
            return null;
        }

        if (FindTopLevelOp(text, '+', '-') is int addAt)
        {
            if (addAt == 0)
            {
                float[]? right = Evaluate(text[1..], lookup);
                return right is null ? null : text[0] == '-' ? [.. right.Select(v => -v)] : right;
            }

            return Combine(Evaluate(text[..addAt], lookup), Evaluate(text[(addAt + 1)..], lookup), text[addAt]);
        }

        if (FindTopLevelOp(text, '*', '/') is int mulAt)
            return Combine(Evaluate(text[..mulAt], lookup), Evaluate(text[(mulAt + 1)..], lookup), text[mulAt]);

        if (ExactNumber().IsMatch(text))
            return [ParseFloat(text)];

        if (ExactName().IsMatch(text))
            return lookup(text);

        try
        {
            BuildValue value = BuildExpression.Parse(text).Evaluate(name => lookup(name) is [float one] ? new BuildValue(one, false) : null);
            return [(float)value.Number];
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static bool IsLiteral(string text)
    {
        if (ExactNumber().IsMatch(text))
            return true;
        if (ExactFloat2().Match(text) is { Success: true } vec)
        {
            List<string> parts = SplitTopLevel(vec.Groups[1].Value, ',');
            return parts.Count is 1 or 2 && parts.All(p => ExactNumber().IsMatch(p.Trim()));
        }

        return false;
    }

    public static int? FindTopLevelOp(string text, char a, char b)
    {
        int depth = 0;
        for (int i = text.Length - 1; i >= 0; i--)
        {
            char c = text[i];
            if (c is ')' or ']' or '}')
                depth++;
            else if (c is '(' or '[' or '{')
                depth--;
            else if (depth == 0 && (c == a || c == b))
            {
                if ((c is '+' or '-') && i > 0 && text[i - 1] is 'e' or 'E' && i > 1 && char.IsDigit(text[i - 2]))
                    continue;
                if (i > 0 && (c is '+' or '-'))
                {
                    int prev = i - 1;
                    while (prev >= 0 && char.IsWhiteSpace(text[prev]))
                        prev--;
                    if (prev >= 0 && text[prev] is '+' or '-' or '*' or '/' or ',' or '(')
                        continue;
                }

                return i;
            }
        }

        return null;
    }

    public static float ParseFloat(string number) =>
        float.Parse(number.TrimEnd('f', 'F'), NumberStyles.Float, CultureInfo.InvariantCulture);

    private static float[]? Combine(float[]? a, float[]? b, char op)
    {
        if (a is null || b is null)
            return null;
        if (a.Length == 1 && b.Length == 1)
            return [ApplyOp(a[0], b[0], op)];
        if (a.Length == 2 && b.Length == 2)
            return [ApplyOp(a[0], b[0], op), ApplyOp(a[1], b[1], op)];
        if (a.Length == 2 && b.Length == 1)
            return [ApplyOp(a[0], b[0], op), ApplyOp(a[1], b[0], op)];
        if (a.Length == 1 && b.Length == 2)
            return [ApplyOp(a[0], b[0], op), ApplyOp(a[0], b[1], op)];
        return null;
    }

    private static float ApplyOp(float a, float b, char op) => op switch
    {
        '+' => a + b,
        '-' => a - b,
        '*' => a * b,
        '/' => MathF.Abs(b) < 1e-9f ? float.NaN : a / b,
        _ => float.NaN,
    };

    private static string StripOuterParens(string text)
    {
        while (text.Length >= 2 && text[0] == '(' && text[^1] == ')')
        {
            int depth = 0;
            bool wraps = true;
            for (int i = 0; i < text.Length - 1; i++)
            {
                if (text[i] == '(') depth++;
                else if (text[i] == ')') depth--;
                if (depth == 0) { wraps = false; break; }
            }

            if (!wraps)
                break;
            text = text[1..^1].Trim();
        }

        return text;
    }

    private static List<string> SplitTopLevel(string text, char sep)
    {
        List<string> parts = [];
        int depth = 0, start = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] is '(' or '[' or '{')
                depth++;
            else if (i < text.Length && text[i] is ')' or ']' or '}')
                depth--;
            else if (i == text.Length || (text[i] == sep && depth == 0))
            {
                parts.Add(text[start..i].Trim());
                start = i + 1;
            }
        }

        return parts;
    }
}
