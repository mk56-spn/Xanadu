using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>Conservative bounding footprint of an SDF shape expression in centred item-pixel coordinates.</summary>
internal sealed record ShapeFootprint(string Centre, string HalfSize, string Margin, float Cost, string? Angle = null)
{
    public EmitterBound ToBound()
    {
        string expanded = $"({HalfSize}) + float2({Margin})";
        return Angle is not null ? new RotatedBoxBound(Centre, expanded, Angle) : new BoxBound(Centre, expanded);
    }
}

/// <summary>
/// Derives tight conservative bounding boxes for <c>xanadu.prims</c> + <c>xanadu.shape</c> SDF expressions,
/// including chained transforms (<c>.moved</c>, <c>.rotated</c>, <c>.scaled</c>, <c>.anchored</c>, <c>.repeated</c>),
/// boolean joins (<c>.or</c>, <c>.melted</c>, <c>.and</c>, <c>.minus</c>), and draw suffixes (<c>.filled</c>,
/// <c>.stroked</c>, <c>.outlined</c>, <c>.haloed</c>, <c>.feathered</c>, <c>.shadowed</c>).
/// </summary>
internal static partial class SlangShapeBounds
{
    [GeneratedRegex(@"^([A-Za-z_]\w*)")]
    private static partial Regex LeadingIdent();

    /// <summary>Fallback per-pixel cost estimates matching <c>prims.slang</c> <c>/// @cost</c> tags.</summary>
    private static readonly Dictionary<string, float> DefaultCosts = new(StringComparer.Ordinal)
    {
        ["Circle"] = 1, ["Line"] = 2, ["Box"] = 2, ["CornerBox"] = 3, ["ChamferBox"] = 3,
        ["Cross"] = 3, ["Arc"] = 4, ["Triangle"] = 3, ["Parallelogram"] = 4, ["Star6"] = 3,
        ["Moon"] = 4, ["Ellipse"] = 5, ["Polygon"] = 3, ["Star"] = 3, ["Rhombus"] = 2,
        ["Trapezoid"] = 3, ["Spike"] = 3, ["Pie"] = 3, ["Heart"] = 3, ["Vesica"] = 2,
        ["Saltire"] = 2, ["TaperedLine"] = 3, ["Arch"] = 5, ["Squircle"] = 3, ["Egg"] = 3,
    };

    /// <summary>Evaluates the bounding footprint of <paramref name="expr"/>, or null if unbounded or unrecognized.</summary>
    public static ShapeFootprint? TryEvaluate(string expr, IReadOnlyDictionary<string, ShapeFootprint> known,
        IReadOnlyDictionary<string, float>? costs)
    {
        string text = expr.Trim();
        if (text.Length == 0)
            return null;

        Match head = LeadingIdent().Match(text);
        if (!head.Success)
            return null;

        string name = head.Groups[1].Value;
        int pos = head.Length;
        while (pos < text.Length && char.IsWhiteSpace(text[pos]))
            pos++;

        ShapeFootprint? fp;
        if (pos < text.Length && text[pos] == '(')
        {
            List<string>? args = SlangMeshEmitters.SplitArgs(text, pos, out int close);
            if (args is null)
                return null;
            fp = Primitive(name, args, costs);
            pos = close + 1;
        }
        else if (known.TryGetValue(name, out ShapeFootprint? existing))
        {
            fp = existing;
        }
        else
        {
            return null;
        }

        if (fp is null)
            return null;

        // Walk chained `.method(args)` calls.
        while (pos < text.Length)
        {
            while (pos < text.Length && char.IsWhiteSpace(text[pos]))
                pos++;
            if (pos >= text.Length)
                break;
            if (text[pos] != '.')
                return null;
            pos++;
            while (pos < text.Length && char.IsWhiteSpace(text[pos]))
                pos++;
            Match methodMatch = LeadingIdent().Match(text[pos..]);
            if (!methodMatch.Success)
                return null;
            string method = methodMatch.Groups[1].Value;
            pos += methodMatch.Length;
            while (pos < text.Length && char.IsWhiteSpace(text[pos]))
                pos++;
            if (pos >= text.Length || text[pos] != '(')
                return null;
            List<string>? args = SlangMeshEmitters.SplitArgs(text, pos, out int close);
            if (args is null)
                return null;
            pos = close + 1;

            fp = ApplyMethod(fp, method, args, known, costs);
            if (fp is null)
                return null;
        }

        return fp;
    }

    /// <summary>Applies a mutating placement method (<c>move</c>, <c>rotate</c>, <c>scale</c>, <c>anchor</c>) to a tracked shape.</summary>
    public static ShapeFootprint? ApplyMutating(ShapeFootprint fp, string method, List<string> args) => method switch
    {
        "move" when args.Count >= 1 => Move(fp, args[0]),
        "anchor" when args.Count >= 1 => Move(fp, $"({args[0]}) * v.rest.size"),
        "scale" when args.Count >= 1 => Scale(fp, args[0]),
        "rotate" when args.Count >= 1 => Rotate(fp, args[0]),
        _ => null,
    };

    private static ShapeFootprint? Primitive(string name, List<string> a, IReadOnlyDictionary<string, float>? costs)
    {
        float cost = costs is not null && costs.TryGetValue(name, out float c) ? c : DefaultCosts.GetValueOrDefault(name, 0);
        if (cost <= 0)
            return null;

        string Arg(int i, string fallback) => i < a.Count ? a[i] : fallback;
        const string zero = "float2(0)";
        const string pad = "4.0";

        return name switch
        {
            "Circle" when a.Count >= 1 => new ShapeFootprint(zero, $"float2(abs({a[0]}))", pad, cost),
            "Box" or "CornerBox" or "ChamferBox" or "Cross" or "Rhombus" or "Squircle" when a.Count >= 1 =>
                new ShapeFootprint(zero, $"abs({a[0]}) * 0.5", pad, cost),
            "Ellipse" when a.Count >= 1 => new ShapeFootprint(zero, $"abs({a[0]})", pad, cost),
            "Arc" when a.Count >= 2 => new ShapeFootprint(zero, $"float2(abs({a[0]}) + abs({a[1]}) * 0.5)", pad, cost),
            "Star6" when a.Count >= 1 => new ShapeFootprint(zero, $"float2(abs({a[0]}) * 2.05)", pad, cost),
            "Triangle" when a.Count >= 1 => new ShapeFootprint(zero, $"float2(abs({a[0]}) * 1.2)", pad, cost),
            "Pie" or "Egg" when a.Count >= 1 =>
                new ShapeFootprint(zero, $"float2(abs({a[0]}) * 1.15)", pad, cost),
            "Polygon" or "Star" when a.Count >= 2 => new ShapeFootprint(zero, $"float2(abs({a[1]}) * 1.05)", pad, cost),
            "Moon" when a.Count >= 1 => new ShapeFootprint(zero, $"float2(abs({a[0]}))", pad, cost),
            "Heart" when a.Count >= 1 => new ShapeFootprint(zero, $"float2(abs({a[0]}))", pad, cost),
            "Vesica" when a.Count >= 1 => new ShapeFootprint(zero, $"float2(abs({a[0]}))", pad, cost),
            "Saltire" when a.Count >= 2 => new ShapeFootprint(zero, $"float2(abs({a[0]}) * 0.5 + abs({a[1]}))", pad, cost),
            "Parallelogram" when a.Count >= 3 =>
                new ShapeFootprint(zero, $"float2(abs({a[0]}) * 0.5 + abs({a[2]}), abs({a[1]}) * 0.5)", pad, cost),
            "Trapezoid" when a.Count >= 3 =>
                new ShapeFootprint(zero, $"float2(max(abs({a[0]}), abs({a[1]})) * 0.5, abs({a[2]}) * 0.5)", pad, cost),
            "Spike" when a.Count >= 2 => new ShapeFootprint(zero, $"float2(abs({a[0]}) * 0.5, abs({a[1]}) * 0.5)", pad, cost),
            "Line" when a.Count >= 2 => new ShapeFootprint(
                $"(({a[0]}) + ({a[1]})) * 0.5",
                $"abs(({a[1]}) - ({a[0]})) * 0.5 + float2(abs({Arg(2, "0.0")}) * 0.5)", pad, cost),
            "TaperedLine" when a.Count >= 4 => new ShapeFootprint(
                $"(({a[0]}) + ({a[1]})) * 0.5",
                $"abs(({a[1]}) - ({a[0]})) * 0.5 + float2(max(abs({a[2]}), abs({a[3]})) * 0.5)", pad, cost),
            "Arch" when a.Count >= 3 => ArchBound(a[0], a[1], a[2], Arg(3, "0.0"), cost),
            _ => null,
        };
    }

    private static ShapeFootprint ArchBound(string p0, string ctrl, string p1, string width, float cost)
    {
        string lo = $"min(min({p0}, {ctrl}), {p1})";
        string hi = $"max(max({p0}, {ctrl}), {p1})";
        return new ShapeFootprint($"(({lo}) + ({hi})) * 0.5", $"(({hi}) - ({lo})) * 0.5 + float2(abs({width}) * 0.5)", "4.0", cost);
    }

    private static ShapeFootprint? ApplyMethod(ShapeFootprint fp, string method, List<string> a,
        IReadOnlyDictionary<string, ShapeFootprint> known, IReadOnlyDictionary<string, float>? costs)
    {
        string Arg(int i, string fallback) => i < a.Count ? a[i] : fallback;
        switch (method)
        {
            case "moved" when a.Count >= 1:
                return Move(fp, a[0]);
            case "anchored" when a.Count >= 1:
                return Move(fp, $"({a[0]}) * v.rest.size");
            case "scaled" when a.Count >= 1:
                return Scale(fp, a[0]);
            case "rotated" when a.Count >= 1:
                return Rotate(fp, a[0]);
            case "grown" when a.Count >= 1:
                return fp with { Margin = $"({fp.Margin}) + abs({a[0]})" };
            case "hollowed" when a.Count >= 1:
                return fp with { Margin = $"({fp.Margin}) + abs({a[0]}) * 0.5" };
            case "elongated" when a.Count >= 1:
                return BakeRotation(fp) with { HalfSize = $"({BakeRotation(fp).HalfSize}) + abs({a[0]}) * 0.5" };
            case "repeated" when a.Count >= 2:
                return new ShapeFootprint("float2(0)", $"float2(abs({a[1]})) + float2(length(({fp.HalfSize}) + abs({fp.Centre})))", fp.Margin, fp.Cost + 2);
            case "mirrored":
            {
                ShapeFootprint b = BakeRotation(fp);
                return b with { Centre = "float2(0)", HalfSize = $"abs({b.Centre}) + ({b.HalfSize})" };
            }
            case "swirled":
                return BakeRotation(fp) with { HalfSize = $"float2(length({BakeRotation(fp).HalfSize}))" };
            case "tiled" when a.Count >= 2:
            {
                ShapeFootprint b = BakeRotation(fp);
                return b with { HalfSize = $"({b.HalfSize}) + abs({a[0]}) * abs({a[1]})", Cost = b.Cost + 2 };
            }
            case "tiled":
                return null; // infinite tiling cannot be bounded to a sub-quad
            case "or" or "xor" when a.Count >= 1:
                return TryEvaluate(a[0], known, costs) is { } otherOr ? Union(fp, otherOr, "0.0", 0) : null;
            case "melted" when a.Count >= 2:
                return TryEvaluate(a[0], known, costs) is { } otherMelt ? Union(fp, otherMelt, $"abs({a[1]})", 1) : null;
            case "and" or "minus" when a.Count >= 1:
                return TryEvaluate(a[0], known, costs) is { } otherSub ? fp with { Cost = fp.Cost + otherSub.Cost } : null;
            case "meltedAnd" or "meltedMinus" when a.Count >= 2:
                return TryEvaluate(a[0], known, costs) is { } otherMSub ? fp with { Margin = $"({fp.Margin}) + abs({a[1]})", Cost = fp.Cost + otherMSub.Cost + 1 } : null;
            case "measured":
                return fp;
            case "filled":
                return fp with { Margin = $"({fp.Margin}) + max({Arg(0, "1.0")}, 2.0) + 2.0" };
            case "stroked" when a.Count >= 1:
                return fp with { Margin = $"({fp.Margin}) + abs({a[0]}) * 0.5 + max({Arg(1, "1.0")}, 2.0) + 2.0" };
            case "outlined" when a.Count >= 1:
            {
                // outlined(width[, soft]) or Box.outlined(sides, width[, soft])
                string width = a.Count >= 2 && a[0].Contains("side.", StringComparison.Ordinal) ? a[1] : a[0];
                return fp with { Margin = $"({fp.Margin}) + abs({width}) + 4.0" };
            }
            case "feathered" when a.Count >= 1:
                return fp with { Margin = $"({fp.Margin}) + abs({a[0]}) + 4.0" };
            case "haloed" when a.Count >= 1:
                return fp with { Margin = $"({fp.Margin}) + abs({a[0]}) + 6.0" };
            case "shadowed" when a.Count >= 2:
            {
                ShapeFootprint shifted = Move(fp, a[0]);
                return Union(fp, shifted, $"abs({a[1]}) * 2.5 + 8.0", 0);
            }
            default:
                return null;
        }
    }

    private static ShapeFootprint Move(ShapeFootprint fp, string offset) =>
        fp with { Centre = fp.Centre == "float2(0)" ? offset : $"({fp.Centre}) + ({offset})" };

    private static ShapeFootprint Scale(ShapeFootprint fp, string factor) =>
        fp with { HalfSize = $"({fp.HalfSize}) * abs({factor})" };

    private static ShapeFootprint Rotate(ShapeFootprint fp, string angle)
    {
        if (fp.Angle is null)
            return fp with { Angle = angle };
        return fp with { Angle = $"({fp.Angle}) + ({angle})" };
    }

    private static ShapeFootprint BakeRotation(ShapeFootprint fp) =>
        fp.Angle is null ? fp : fp with { HalfSize = $"float2(length({fp.HalfSize}))", Angle = null };

    private static ShapeFootprint Union(ShapeFootprint a, ShapeFootprint b, string extraMargin, float extraCost)
    {
        ShapeFootprint ba = BakeRotation(a);
        ShapeFootprint bb = BakeRotation(b);
        string ha = $"({ba.HalfSize}) + float2({ba.Margin})";
        string hb = $"({bb.HalfSize}) + float2({bb.Margin})";
        string lo = $"min(({ba.Centre}) - ({ha}), ({bb.Centre}) - ({hb}))";
        string hi = $"max(({ba.Centre}) + ({ha}), ({bb.Centre}) + ({hb}))";
        return new ShapeFootprint($"(({lo}) + ({hi})) * 0.5", $"(({hi}) - ({lo})) * 0.5",
            extraMargin == "0.0" ? "4.0" : $"({extraMargin}) + 4.0", ba.Cost + bb.Cost + extraCost);
    }
}
