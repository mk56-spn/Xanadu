using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>The tight bounding mesh shape for one localized light emitter in centred item-pixel space.</summary>
internal abstract record EmitterBound
{
    /// <summary>How many instanced copies this bound draws (1 for a single quad, more for presets like stageShow/fan).</summary>
    public virtual int MeshCount => 1;
}

/// <summary>An oriented quad along segment <see cref="A"/>..<see cref="B"/> padded by <see cref="Pad"/> pixels on all sides.</summary>
internal sealed record SegmentBound(string A, string B, string Pad) : EmitterBound;

/// <summary>A trapezoid wedge from <see cref="Origin"/> along <see cref="Angle"/> with half-angle <see cref="Spread"/> and length <see cref="Range"/>.</summary>
internal sealed record ConeBound(string Origin, string Angle, string Spread, string Range, string BackPad) : EmitterBound;

/// <summary>An axis-aligned quad around <see cref="Centre"/> with half-extents <see cref="HalfSize"/>.</summary>
internal sealed record BoxBound(string Centre, string HalfSize) : EmitterBound;

/// <summary>A rotated quad around <see cref="Centre"/> with half-extents <see cref="HalfSize"/> turned by <see cref="Angle"/> radians.</summary>
internal sealed record RotatedBoxBound(string Centre, string HalfSize, string Angle) : EmitterBound;

/// <summary><c>beams.stageShow</c> decomposed into 6 tight copies: 4 sweeping cone wedges and 2 corner lamp boxes.</summary>
internal sealed record StageShowBound(string Size, string LeftTint, string RightTint, string Speed) : EmitterBound
{
    public override int MeshCount => 6;
}

/// <summary><c>beams.fan</c> decomposed into per-beam cone wedges.</summary>
internal sealed record FanBound(string Origin, string Count, string BaseAngle, string FanArc, string Spread, string Range, string Speed, int FixedCopies) : EmitterBound
{
    public override int MeshCount => FixedCopies > 0 ? FixedCopies : 9;
}

/// <summary>One recognized localized emitter call inside a shader statement.</summary>
internal sealed record RecognizedEmitter(string Method, string FullCall, EmitterBound Bound, float Cost);

/// <summary>
/// Recognizes localized light primitives from <c>xanadu.beams</c> and <c>xanadu.flare</c> and derives their tight
/// bounding mesh geometry in centred item-pixel coordinates (the same space as <c>i.canvas.centred</c>).
/// </summary>
internal static partial class SlangMeshEmitters
{
    [GeneratedRegex(@"\b(beams|flare)\s*\.\s*([A-Za-z_]\w*)\s*\(")]
    private static partial Regex EmitterCall();

    /// <summary>Fallback per-pixel cost estimates when library <c>@cost</c> tags aren't supplied.</summary>
    private static readonly Dictionary<string, float> DefaultCosts = new(StringComparer.Ordinal)
    {
        ["laser"] = 3, ["laserHit"] = 8, ["spotlight"] = 5, ["lightCone"] = 7, ["sweep"] = 5,
        ["fan"] = 18, ["ribbon"] = 4, ["plasma"] = 12, ["stageShow"] = 20,
        ["core"] = 1, ["glow"] = 1, ["streak"] = 2, ["cross"] = 3, ["anamorphic"] = 4,
        ["starburst"] = 4, ["rainbowRing"] = 4, ["iris"] = 3, ["ghosts"] = 14,
        ["causticArc"] = 3, ["corona"] = 6, ["godRays"] = 6, ["sparkle"] = 3,
        ["cinematic"] = 24, ["sun"] = 10, ["glint"] = 3,
    };

    /// <summary>Finds all recognized <c>beams.*</c> and <c>flare.*</c> emitter calls in <paramref name="expression"/>.</summary>
    public static List<RecognizedEmitter> Find(string expression, Func<string, string?> centreOf, IReadOnlyDictionary<string, float>? costs)
    {
        var found = new List<RecognizedEmitter>();
        foreach (Match match in EmitterCall().Matches(expression))
        {
            string ns = match.Groups[1].Value;
            string method = match.Groups[2].Value;
            int open = match.Index + match.Length - 1;
            List<string>? args = SplitArgs(expression, open, out int close);
            if (args is null || args.Count == 0)
                continue;
            string fullCall = expression[match.Index..(close + 1)];
            float cost = costs is not null && costs.TryGetValue(method, out float tagged)
                ? tagged
                : DefaultCosts.GetValueOrDefault(method, 0);
            EmitterBound? bound = ns == "beams"
                ? BeamBound(method, args)
                : FlareBound(method, args, centreOf);
            if (bound is not null && cost > 0)
                found.Add(new RecognizedEmitter(method, fullCall, bound, cost));
        }

        return found;
    }

    /// <summary>Combines multiple bounds from the same additive layer into one conservative bound, or null if incompatible.</summary>
    public static EmitterBound? Combine(IReadOnlyList<RecognizedEmitter> emitters)
    {
        if (emitters.Count == 0)
            return null;
        if (emitters.Count == 1)
            return emitters[0].Bound;

        // Multi-copy presets only combine when they are the sole emitter in their layer.
        foreach (RecognizedEmitter e in emitters)
            if (e.Bound is StageShowBound or FanBound)
                return null;

        // If every emitter is a box or rotated box, merge into one tight axis-aligned bounding box.
        string? sharedCentre = null;
        bool sameCentre = true;
        var boxes = new List<(string Centre, string Half)>();
        foreach (RecognizedEmitter e in emitters)
        {
            (string c, string h)? box = e.Bound switch
            {
                BoxBound b => (b.Centre, b.HalfSize),
                RotatedBoxBound r => (r.Centre, $"float2(length({r.HalfSize}))"),
                SegmentBound s => ($"(({s.A}) + ({s.B})) * 0.5", $"abs(({s.B}) - ({s.A})) * 0.5 + float2({s.Pad})"),
                _ => null,
            };
            if (box is null)
                return null;
            sharedCentre ??= box.Value.c;
            if (box.Value.c != sharedCentre)
                sameCentre = false;
            boxes.Add(box.Value);
        }

        if (sameCentre && sharedCentre is not null)
        {
            string half = boxes[0].Half;
            for (int k = 1; k < boxes.Count; k++)
                half = $"max({half}, {boxes[k].Half})";
            return new BoxBound(sharedCentre, half);
        }

        string lo = $"({boxes[0].Centre}) - ({boxes[0].Half})";
        string hi = $"({boxes[0].Centre}) + ({boxes[0].Half})";
        for (int k = 1; k < boxes.Count; k++)
        {
            lo = $"min({lo}, ({boxes[k].Centre}) - ({boxes[k].Half}))";
            hi = $"max({hi}, ({boxes[k].Centre}) + ({boxes[k].Half}))";
        }

        return new BoxBound($"(({lo}) + ({hi})) * 0.5", $"(({hi}) - ({lo})) * 0.5");
    }

    private static EmitterBound? BeamBound(string method, List<string> a)
    {
        string Arg(int index, string fallback) => index < a.Count ? a[index] : fallback;
        switch (method)
        {
            case "laser" when a.Count >= 3:
                return new SegmentBound(a[1], a[2], $"max(({Arg(4, "32.0")}) * 2.5, ({Arg(3, "6.0")}) * 2.0) + 8.0");
            case "laserHit" when a.Count >= 3:
                return new SegmentBound(a[1], a[2], $"max(max(({Arg(5, "34.0")}) * 2.5, ({Arg(6, "26.0")}) * 4.5), ({Arg(4, "6.0")}) * 2.5) + 12.0");
            case "ribbon" when a.Count >= 3:
                return new SegmentBound(a[1], a[2], $"abs({Arg(4, "24.0")}) + ({Arg(3, "10.0")}) * 3.5 + 8.0");
            case "plasma" when a.Count >= 3:
                return new SegmentBound(a[1], a[2], $"abs({Arg(5, "26.0")}) * 1.6 + ({Arg(4, "8.0")}) * 5.0 + 12.0");
            case "spotlight" when a.Count >= 3:
                return new ConeBound(a[1], a[2], Arg(3, "0.22"), Arg(4, "480.0"), "16.0");
            case "lightCone" when a.Count >= 3:
                return new ConeBound(a[1], a[2], Arg(4, "0.22"), Arg(5, "480.0"), "140.0");
            case "sweep" when a.Count >= 3:
            {
                string angle = $"({a[2]}) + sin(time * ({Arg(4, "0.9")}) + ({Arg(7, "0.0")}) * TAU) * ({Arg(3, "0.65")})";
                return new ConeBound(a[1], angle, Arg(5, "0.16"), Arg(6, "520.0"), "16.0");
            }
            case "stageShow" when a.Count >= 2:
                return new StageShowBound(a[1], Arg(2, "colour(0.25, 0.8, 1.0)"), Arg(3, "colour(1.0, 0.25, 0.75)"), Arg(4, "1.0"));
            case "fan" when a.Count >= 2:
            {
                string count = Arg(2, "5");
                int fixedCopies = int.TryParse(count.Trim(), out int n) ? Math.Clamp(n, 1, 9) : 0;
                return new FanBound(a[1], count, Arg(3, "1.5707963"), Arg(4, "1.1"), Arg(5, "0.075"), Arg(6, "480.0"), Arg(7, "0.8"), fixedCopies);
            }
            default:
                return null;
        }
    }

    private static EmitterBound? FlareBound(string method, List<string> a, Func<string, string?> centreOf)
    {
        string Arg(int index, string fallback) => index < a.Count ? a[index] : fallback;
        // Position-and-origin functions take (position, origin, ...).
        switch (method)
        {
            case "ghosts" when a.Count >= 2:
                return new SegmentBound($"({a[1]}) * 0.4", $"-({a[1]}) * 3.0", $"90.0 * max({Arg(5, "1.0")}, 0.1) + 24.0");
            case "causticArc" when a.Count >= 2:
                return new BoxBound($"-({a[1]}) * 0.75", $"float2(({Arg(2, "190.0")}) * (1.0 + ({Arg(4, "0.09")}) * 2.0) + ({Arg(3, "22.0")}) * 3.0 + 16.0)");
            case "sun" when a.Count >= 2:
                return new BoxBound(a[1], $"float2(340.0 * max({Arg(3, "1.0")}, 0.1) + 24.0)");
        }

        // Offset-point functions take (p, ...) where p = pos - centre.
        string? centre = centreOf(a[0]);
        if (centre is null)
            return null;

        return method switch
        {
            "core" => new BoxBound(centre, $"float2(({Arg(1, "16.0")}) * 3.5 + 8.0)"),
            "glow" => new BoxBound(centre, $"float2(({Arg(1, "80.0")}) * 5.0 + 16.0)"),
            "streak" => new RotatedBoxBound(centre, $"float2(({Arg(1, "260.0")}) * 1.6 + 16.0, ({Arg(2, "6.0")}) * 8.0 + 16.0)", Arg(3, "0.0")),
            "anamorphic" => new RotatedBoxBound(centre, $"float2(({Arg(1, "420.0")}) * 1.6 + 24.0, ({Arg(2, "6.0")}) * 10.0 + 24.0)", Arg(4, "0.0")),
            "cross" => new BoxBound(centre, $"float2(({Arg(1, "220.0")}) * 1.5 + 16.0)"),
            "starburst" => new BoxBound(centre, $"float2(({Arg(1, "200.0")}) * 1.5 + 16.0)"),
            "rainbowRing" => new BoxBound(centre, $"float2(({Arg(1, "130.0")}) * (1.0 + ({Arg(3, "0.08")}) * 2.0) + ({Arg(2, "14.0")}) * 3.0 + 16.0)"),
            "iris" => new BoxBound(centre, $"float2(({Arg(1, "36.0")}) * 1.5 + 16.0)"),
            "corona" => new BoxBound(centre, $"float2(({Arg(1, "160.0")}) * 1.8 + 16.0)"),
            "godRays" => new BoxBound(centre, $"float2(({Arg(1, "280.0")}) * 1.5 + 16.0)"),
            "sparkle" => new BoxBound(centre, $"float2(({Arg(1, "48.0")}) * 1.5 + 12.0)"),
            "glint" => new BoxBound(centre, $"float2(({Arg(1, "48.0")}) * 1.5 + 12.0)"),
            _ => null,
        };
    }

    /// <summary>Splits a comma-separated argument list starting at <paramref name="openParen"/>, respecting nesting.</summary>
    public static List<string>? SplitArgs(string text, int openParen, out int closeParen)
    {
        closeParen = -1;
        if (openParen < 0 || openParen >= text.Length || text[openParen] != '(')
            return null;
        var args = new List<string>();
        int depth = 0, start = openParen + 1;
        for (int i = openParen; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch is '(' or '[' or '{')
                depth++;
            else if (ch is ')' or ']' or '}')
            {
                depth--;
                if (depth == 0)
                {
                    string tail = text[start..i].Trim();
                    if (tail.Length > 0 || args.Count > 0)
                        args.Add(tail);
                    closeParen = i;
                    return args;
                }
            }
            else if (ch == ',' && depth == 1)
            {
                args.Add(text[start..i].Trim());
                start = i + 1;
            }
        }

        return null;
    }
}
