using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// One image a library <c>[Block]</c> owns: <c>Image&lt;float4&gt; colour;</c>, <c>[Precise] Image&lt;float4&gt; world;</c>,
/// <c>[Depth] Image&lt;float&gt; depth;</c>. Kept outside the Slang struct so the block stays pure pointers in every stage,
/// laid into <see cref="StackBuild.Images"/> as <c>name_part</c> and referenced as <c>name.part</c>.
/// </summary>
public sealed record BlockImagePart(string Name, string Type, string Format, float Clear,
    ImageLife Life = ImageLife.Frame, bool Depth = false, float Scale = 0);

/// <summary>Reads, lays out and rewrites <see cref="BlockImagePart"/>s declared inside library blocks.</summary>
internal static partial class BlockImages
{
    [GeneratedRegex(@"^(?<attributes>(?:\[\s*\w+\s*(?:\([^\]]*\))?\s*\]\s*)*)(?:public\s+)?Image\s*<\s*(?<type>\w+)\s*>\s+(?<name>\w+)\s*$", RegexOptions.Singleline)]
    private static partial Regex Field();

    [GeneratedRegex(@"\[\s*(?<word>Precise|Compact|Depth|Clear|Scale|Kept|Cached)\s*(?:\((?<argument>[^\]]*)\))?\s*\]")]
    private static partial Regex Attribute();

    /// <summary>Whether <paramref name="statement"/> is an <c>Image&lt;T&gt;</c> field of a block.</summary>
    public static bool IsImage(string statement) => Field().IsMatch(statement);

    /// <summary>Reads an <c>Image&lt;T&gt;</c> block field; returns false when <paramref name="statement"/> is not one.</summary>
    public static bool TryRead(string statement, int start, Func<string, BuildValue?> constant, out BlockImagePart? part)
    {
        part = null;
        Match m = Field().Match(statement);
        if (!m.Success)
            return false;
        string type = m.Groups["type"].Value;
        string name = m.Groups["name"].Value;
        var attrs = new Dictionary<string, string>();
        foreach (Match a in Attribute().Matches(m.Groups["attributes"].Value))
            attrs[a.Groups["word"].Value] = a.Groups["argument"].Value.Trim();

        bool depth = attrs.ContainsKey("Depth");
        if (depth && type != "float")
            throw new BuildProblem(start, $"a [Depth] image in a block holds float: [Depth] Image<float> {name};.");
        string? precision = attrs.ContainsKey("Precise") ? "Precise" : attrs.ContainsKey("Compact") ? "Compact" : null;
        string format = depth ? "d32f"
            : Texel.Of(type, precision)?.Format
              ?? throw new BuildProblem(start, $"an image holds {string.Join(", ", Texel.Types)}; not {type}.");
        float clear = attrs.TryGetValue("Clear", out string? clearExpr) && clearExpr.Length > 0
            ? (float)BuildPasses.Evaluate(BuildPasses.ParseAt(clearExpr, start), start, constant).Number
            : depth ? 1f : 0f;
        float scale = attrs.TryGetValue("Scale", out string? scaleExpr) && scaleExpr.Length > 0
            ? (float)BuildPasses.Evaluate(BuildPasses.ParseAt(scaleExpr, start), start, constant).Number
            : 0f;
        ImageLife life = attrs.ContainsKey("Cached") ? ImageLife.Cached : attrs.ContainsKey("Kept") ? ImageLife.Kept : ImageLife.Frame;
        part = new BlockImagePart(name, type, format, clear, life, depth, scale);
        return true;
    }

    /// <summary>Adds each image owned by <paramref name="block"/> to <paramref name="images"/> and records its index.</summary>
    public static void Lay(BlockType block, string name, string declared, int start, int end,
        List<BuildImage> images, Dictionary<string, int> laid)
    {
        foreach (BlockImagePart part in block.Images)
        {
            string own = $"{name}_{part.Name}";
            laid[part.Name] = images.Count;
            images.Add(new BuildImage(own, part.Format, part.Type, part.Clear, start, end, part.Life,
                Size: part.Scale > 0 ? new ImageSize(Scale: part.Scale) : default, Depth: part.Depth, Bundle: declared));
        }
    }

    /// <summary>Rewrites <c>block.image</c> (and <c>block.image.size</c>) in user code to the laid image name.</summary>
    public static void RewriteReferences(string blank, IReadOnlyList<BuildBundle> bundles, IReadOnlyList<BuildImage> images,
        List<(int Start, int End, string Text)> spans)
    {
        foreach (BuildBundle bundle in bundles)
        {
            if (bundle.Images.Count == 0)
                continue;
            foreach ((string part, int index) in bundle.Images)
            {
                BuildImage image = images[index];
                string pattern = $@"(?<![\w.:]){Regex.Escape(bundle.Name)}\.{Regex.Escape(part)}(\.size)?\b";
                foreach (Match m in Regex.Matches(blank, pattern))
                {
                    if (spans.Exists(span => m.Index < span.End && span.Start < m.Index + m.Length))
                        continue;
                    spans.Add((m.Index, m.Index + m.Length, m.Groups[1].Success ? image.SizeExpression() : image.Name));
                }
            }
        }
    }
}
