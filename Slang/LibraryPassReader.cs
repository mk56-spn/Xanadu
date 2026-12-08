using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xanadu.Core.Rendering;

namespace Xanadu.Slang;

/// <summary>
/// Reads library-shipped <c>[Pixels]</c>, <c>[Draw]</c> and <c>[MeshDraw]</c> passes from a library module, and blanks
/// their markers before Slang compiles the module.
/// </summary>
internal static partial class LibraryPassReader
{
    [GeneratedRegex(@"\[\s*(?:Pixels|Draw|MeshDraw)\b")]
    private static partial Regex AnyMarker();

    [GeneratedRegex(@"\[\s*(?:Pass|Pixels|Draw|MeshDraw|Opaque|OrderDepth|OneSided|CoversBox)\s*(?:\([^\]]*\))?\s*\]")]
    private static partial Regex BlankableMarker();

    [GeneratedRegex(@"(?<attr>\[\s*Pixels\s*(?:\((?<args>[^\]]*)\))?\s*\])\s*(?:public\s+)?void\s+(?<name>\w+)\s*(?:<(?<generics>[^>]*)>)?\s*\((?<params>[^)]*)\)")]
    private static partial Regex PixelsDecl();

    [GeneratedRegex(@"(?<attrs>(?:\[\s*(?:Opaque|OrderDepth|CoversBox)\s*\]\s*)*)(?<attr>\[\s*Draw\s*\((?<args>[^\]]*)\)\s*\])\s*(?<attrs2>(?:\[\s*(?:Opaque|OrderDepth|CoversBox)\s*\]\s*)*)(?:public\s+)?ItemVertex\s+(?<name>\w+)\s*(?:<(?<generics>[^>]*)>)?\s*\((?<params>[^)]*)\)")]
    private static partial Regex DrawDecl();

    [GeneratedRegex(@"(?<attrs>(?:\[\s*(?:Opaque|OrderDepth|OneSided)\s*\]\s*)*)(?<attr>\[\s*MeshDraw\s*\((?<args>[^\]]*)\)\s*\])\s*(?<attrs2>(?:\[\s*(?:Opaque|OrderDepth|OneSided)\s*\]\s*)*)(?:public\s+)?MeshPart\s+(?<name>\w+)\s*(?:<(?<generics>[^>]*)>)?\s*\((?<params>[^)]*)\)")]
    private static partial Regex MeshDrawDecl();

    public static bool HasMarkers(string code) => AnyMarker().IsMatch(code);

    public static void BlankMarkers(string code, List<(int, int, string)> spans)
    {
        foreach (Match m in BlankableMarker().Matches(code))
            spans.Add((m.Index, m.Index + m.Length, ""));
    }

    /// <summary>Parses a single parameter of a library pass or schedule: scalar, List/Stored, Image, block, or pass.</summary>
    public static BuildParameter? ParseParameter(string raw, string[] generics, bool allowPass)
    {
        string text = Regex.Replace(raw.Trim(), @"\s+", " ");
        Match buffer = Regex.Match(text, @"^(?:List|Stored) ?< ?(?<type>[\w:.]+) ?> (?<name>\w+)$");
        if (buffer.Success)
            return new BuildParameter(buffer.Groups["name"].Value, buffer.Groups["type"].Value);
        Match image = Regex.Match(text, @"^Image ?< ?(?<type>\w+) ?> (?<name>\w+)$");
        if (image.Success)
            return new BuildParameter(image.Groups["name"].Value, null, ImageType: image.Groups["type"].Value);
        Match number = Regex.Match(text, @"^(?<scalar>uint|int|float) (?<name>\w+)$");
        if (number.Success)
            return new BuildParameter(number.Groups["name"].Value, null, number.Groups["scalar"].Value);
        if (allowPass)
        {
            Match pass = Regex.Match(text, @"^pass (?<name>\w+)$");
            if (pass.Success)
                return new BuildParameter(pass.Groups["name"].Value, null, Pass: true);
        }

        Match block = Regex.Match(text, @"^(?<type>[A-Z]\w*) ?(?:< ?(?<holds>[\w:.]+) ?> )?(?<name>\w+)$");
        if (block.Success)
            return new BuildParameter(block.Groups["name"].Value, null, Block: block.Groups["type"].Value,
                Holds: block.Groups["holds"] is { Success: true } holds && !generics.Contains(holds.Value) ? holds.Value : null);
        return null;
    }

    /// <summary>Reads all <c>[Pixels]</c>, <c>[Draw]</c> and <c>[MeshDraw]</c> passes declared in <paramref name="code"/>.</summary>
    public static List<BuildPass> ReadExtra(string code, Func<string, BuildValue?> constant)
    {
        var passes = new List<BuildPass>();
        foreach (Match m in PixelsDecl().Matches(code))
            passes.Add(ReadPixels(m, constant));
        foreach (Match m in DrawDecl().Matches(code))
            passes.Add(ReadDraw(code, m, constant));
        foreach (Match m in MeshDrawDecl().Matches(code))
            passes.Add(ReadMeshDraw(code, m, constant));
        return passes;
    }

    private static BuildPass ReadPixels(Match m, Func<string, BuildValue?> constant)
    {
        string name = m.Groups["name"].Value;
        (int w, int h) = BuildPasses.PixelTile;
        string args = m.Groups["args"].Value.Trim();
        if (args.Length > 0)
        {
            string[] parts = BuildText.SplitTop(args);
            if (parts.Length != 2)
                throw new BuildProblem(m.Index, $"[Pixels] takes tile width and height: [Pixels(8, 8)] void {name}(…).");
            w = (int)BuildPasses.Evaluate(BuildPasses.ParseAt(parts[0], m.Index), m.Index, constant).Long;
            h = (int)BuildPasses.Evaluate(BuildPasses.ParseAt(parts[1], m.Index), m.Index, constant).Long;
        }

        string[] generics = Generics(m.Groups["generics"].Value);
        BuildParameter[] parameters = ReadLeading(m.Groups["params"].Value, 2, generics, m.Index, name, "ItemInput i, Canvas canvas");
        return new BuildPass(name, w * h, null, null, parameters, m.Index, m.Index + m.Groups["attr"].Length)
        {
            Pixels = (w, h),
            Signature = "ItemInput xanaduInput, Canvas xanaduCanvas",
        };
    }

    private static BuildPass ReadDraw(string code, Match m, Func<string, BuildValue?> constant)
    {
        string name = m.Groups["name"].Value;
        string flags = m.Groups["attrs"].Value + " " + m.Groups["attrs2"].Value;
        int across = 1, down = 1;
        string? shade = null, copiesName = null;
        BuildExpression? copies = null;
        BlendMode? blend = null;
        string[] parts = BuildText.SplitTop(m.Groups["args"].Value);
        int positional = 0;
        foreach (string raw in parts)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;
            Match named = Regex.Match(raw, @"^\s*(\w+)\s*:(.*)$", RegexOptions.Singleline);
            if (!named.Success)
            {
                int v = (int)BuildPasses.Evaluate(BuildPasses.ParseAt(raw, m.Index), m.Index, constant).Long;
                if (positional++ == 0) across = v; else down = v;
                continue;
            }

            string key = named.Groups[1].Value, rhs = named.Groups[2].Value.Trim();
            switch (key)
            {
                case "shade": shade = rhs; break;
                case "copies":
                    copies = BuildPasses.ParseAt(rhs, m.Index);
                    if (Regex.IsMatch(rhs, @"^\w+(?:\.\w+)?$")) copiesName = rhs;
                    break;
                case "blend": blend = ParseBlend(rhs, m.Index); break;
                default: throw new BuildProblem(m.Index, $"unknown [Draw] option '{key}' on {name}.");
            }
        }

        DrawOutput[] outputs = shade is null ? [] : DrawOutput.Of(code, shade, m.Index, out string? depthField);
        string? depth = shade is null ? null : DepthFieldOf(code, shade, m.Index);
        string[] generics = Generics(m.Groups["generics"].Value);
        BuildParameter[] parameters = ReadLeading(m.Groups["params"].Value, 1, generics, m.Index, name, "ItemVertex v");
        return new BuildPass(name, 1, null, null, parameters, m.Index, m.Index + m.Groups["attr"].Length)
        {
            Draw = (across, down, shade, outputs),
            DepthField = depth,
            Copies = copies,
            CopiesName = copiesName,
            Blend = blend,
            Translucent = blend is not null,
            Opaque = flags.Contains("Opaque", StringComparison.Ordinal),
            OrderDepth = flags.Contains("OrderDepth", StringComparison.Ordinal),
            CoversBox = flags.Contains("CoversBox", StringComparison.Ordinal),
        };
    }

    private static BuildPass ReadMeshDraw(string code, Match m, Func<string, BuildValue?> constant)
    {
        string name = m.Groups["name"].Value;
        string flags = m.Groups["attrs"].Value + " " + m.Groups["attrs2"].Value;
        int corners = 0, triangles = 0;
        string? shade = null, counts = null, task = null, copiesName = null;
        BuildExpression? copies = null;
        BlendMode? blend = null;
        string[] parts = BuildText.SplitTop(m.Groups["args"].Value);
        int positional = 0;
        foreach (string raw in parts)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;
            Match named = Regex.Match(raw, @"^\s*(\w+)\s*:(.*)$", RegexOptions.Singleline);
            if (!named.Success)
            {
                int v = (int)BuildPasses.Evaluate(BuildPasses.ParseAt(raw, m.Index), m.Index, constant).Long;
                if (positional++ == 0) corners = v; else triangles = v;
                continue;
            }

            string key = named.Groups[1].Value, rhs = named.Groups[2].Value.Trim();
            switch (key)
            {
                case "shade": shade = rhs; break;
                case "counts": counts = rhs; break;
                case "task": task = rhs; break;
                case "copies":
                    copies = BuildPasses.ParseAt(rhs, m.Index);
                    if (Regex.IsMatch(rhs, @"^\w+(?:\.\w+)?$")) copiesName = rhs;
                    break;
                case "blend": blend = ParseBlend(rhs, m.Index); break;
                default: throw new BuildProblem(m.Index, $"unknown [MeshDraw] option '{key}' on {name}.");
            }
        }

        if (corners < 1 || triangles < 1 || corners > BuildPasses.MostMeshParts || triangles > BuildPasses.MostMeshParts)
            throw new BuildProblem(m.Index, $"[MeshDraw] {name} needs 1..{BuildPasses.MostMeshParts} corners and triangles.");
        DrawOutput[] outputs = shade is null ? [] : DrawOutput.Of(code, shade, m.Index, out _);
        string? depth = shade is null ? null : DepthFieldOf(code, shade, m.Index);
        string[] generics = Generics(m.Groups["generics"].Value);
        BuildParameter[] parameters = ReadLeading(m.Groups["params"].Value, 1, generics, m.Index, name, "MeshPart m");
        return new BuildPass(name, 1, null, null, parameters, m.Index, m.Index + m.Groups["attr"].Length)
        {
            Draw = (1, 1, shade, outputs),
            Mesh = (corners, triangles, counts, task),
            DepthField = depth,
            Copies = copies,
            CopiesName = copiesName,
            Blend = blend,
            Translucent = blend is not null,
            Opaque = flags.Contains("Opaque", StringComparison.Ordinal),
            OrderDepth = flags.Contains("OrderDepth", StringComparison.Ordinal),
            OneSided = flags.Contains("OneSided", StringComparison.Ordinal),
        };
    }

    private static string? DepthFieldOf(string code, string shade, int at)
    {
        DrawOutput.Of(code, shade, at, out string? depth);
        return depth;
    }

    private static BlendMode ParseBlend(string mode, int at) =>
        Enum.TryParse(mode, ignoreCase: true, out BlendMode blend) && Enum.IsDefined(blend)
            ? blend
            : throw new BuildProblem(at, $"blend is one of mix, add, sub, mul or premultiplied, not {mode}.");

    private static string[] Generics(string text) =>
        [.. text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(g => g.Split(':')[0].Trim())];

    private static BuildParameter[] ReadLeading(string paramText, int skip, string[] generics, int at, string name, string expectedLead)
    {
        string[] declared = paramText.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (declared.Length < skip)
            throw new BuildProblem(at, $"{name} starts with ({expectedLead}, …).");
        var read = new List<BuildParameter>();
        for (int k = skip; k < declared.Length; k++)
            read.Add(ParseParameter(declared[k], generics, allowPass: false)
                ?? throw new BuildProblem(at, $"unsupported parameter '{declared[k]}' on library pass {name}."));
        return [.. read];
    }
}
