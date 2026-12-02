using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>A graph's image declarations read (<see cref="BuildDeclarations"/>): its texel format, clear, life and size, or a history of another.</summary>
internal static class ImageDeclarations
{
    public static BuildImage Read(Match match, Dictionary<string, DeclaredArgument?> said, System.Func<string, BuildValue?> constant)
    {
        string name = match.Groups["name"].Value, type = match.Groups["type"].Value;
        ImageKind kind = match.Groups["kind"].Value switch
        {
            "Image3D" => ImageKind.Texture3D,
            "ImageArray" => ImageKind.Texture2DArray,
            _ => ImageKind.Texture2D,
        };
        bool depthStencil = said.ContainsKey("DepthStencil");
        bool depth = said.ContainsKey("Depth") || depthStencil;
        string? precision = said.ContainsKey("Precise") ? "Precise" : said.ContainsKey("Compact") || said.ContainsKey("View") ? "Compact" : null;
        string format = depthStencil ? "d24s8" : depth ? "d32f" : Texel.Of(type, precision)?.Format ?? throw new BuildProblem(match.Index, Texel.Of(type, null) is null
            ? $"an image holds {string.Join(", ", Texel.Types)}; not {type}."
            : $"an Image<{type}> can't be [{precision}]: that's for {string.Join(", ", Texel.All.Where(texel => texel.Precision == precision).Select(texel => texel.Type))}.");
        float clear = said.TryGetValue("Clear", out DeclaredArgument? value) && value is not null
            ? (float)BuildPasses.Evaluate(BuildPasses.ParseAt(value.Value, value.Index), value.Index, constant).Number
            : depth ? 1f : 0f;
        ImageLife life = said.ContainsKey("Kept") ? ImageLife.Kept : said.ContainsKey("Cached") ? ImageLife.Cached : ImageLife.Frame;
        (ImageSize size, int depthOrLayers) = SizeOf(match, said, name, kind, constant);
        int mips = MipsOf(said, name, constant);
        return new BuildImage(name, format, type, clear, match.Index, match.Index + match.Length, life,
            Size: size, Shared: said.ContainsKey("Shared"), View: said.ContainsKey("View"), Depth: depth,
            Kind: kind, DepthOrLayers: depthOrLayers, Mips: mips, Stencil: depthStencil);
    }

    public static BuildImage ReadHistory(Match match, Dictionary<string, DeclaredArgument?> said, List<BuildImage> images, int sources)
    {
        string name = match.Groups["name"].Value, type = match.Groups["type"].Value;
        if (said.Keys.Any(word => word != "History"))
            throw new BuildProblem(match.Index, $"a history is its source's copy, so it takes nothing but [History(image)]: [History(image)] Image<T> {name};.");
        string from = said["History"]?.Value.Trim() ?? "";
        int source = images.FindIndex(0, sources, image => image.Name == from);
        if (source < 0)
            throw new BuildProblem(match.Index, $"{name} is the history of {from}, which isn't an Image this graph declares.");
        BuildImage of = images[source];
        if (of.Screen)
            throw new BuildProblem(match.Index, $"{from} is [{(of.View ? "View" : "Shared")}], the frame's, so it keeps no history.");
        if (of.Life is ImageLife.Kept or ImageLife.Cached)
            throw new BuildProblem(match.Index, $"{from} is [{of.Life}]: it already holds last frame's texels, so it needs no history.");
        if (images.Any(image => image.Source == source))
            throw new BuildProblem(match.Index, $"{from} has a history already.");
        if (type != of.Type)
            throw new BuildProblem(match.Index, $"{from} holds {of.Type}, so its history does too: [History({from})] Image<{of.Type}> {name};.");
        return new BuildImage(name, of.Format, of.Type, of.Clear, match.Index, match.Index + match.Length, ImageLife.History, source, of.Size,
            Depth: of.Depth, Kind: of.Kind, DepthOrLayers: of.DepthOrLayers, Mips: of.Mips, Stencil: of.Stencil);
    }

    /// <summary>An image's mip count: 1 without <c>[Mips]</c>, 0 for full chain (<c>[Mips]</c>), or explicit <c>[Mips(n)]</c>.</summary>
    private static int MipsOf(Dictionary<string, DeclaredArgument?> said, string name, System.Func<string, BuildValue?> constant)
    {
        if (!said.TryGetValue("Mips", out DeclaredArgument? mips))
            return 1;
        if (mips is null || string.IsNullOrWhiteSpace(mips.Value))
            return 0;
        double n = BuildPasses.Evaluate(BuildPasses.ParseAt(mips.Value, mips.Index), mips.Index, constant).Number;
        if (n != System.Math.Floor(n) || n is < 1 or > 16)
            throw new BuildProblem(mips.Index, $"[Mips(n)] takes a whole number 1 to 16 ({name} has {n}).");
        return (int)n;
    }

    /// <summary>An image's size and depth/layer count as its declaration gives it.</summary>
    private static (ImageSize Size, int DepthOrLayers) SizeOf(Match match, Dictionary<string, DeclaredArgument?> said, string name,
        ImageKind kind, System.Func<string, BuildValue?> constant)
    {
        double Number(string text, int at) => BuildPasses.Evaluate(BuildPasses.ParseAt(text, at), at, constant).Number;
        said.TryGetValue("Scale", out DeclaredArgument? scaled);
        said.TryGetValue("Size", out DeclaredArgument? sized);
        if (scaled is not null && sized is not null)
            throw new BuildProblem(match.Index, $"{name} has a scale or a size, not both.");

        int depthOrLayers = 1;
        if (kind == ImageKind.Texture3D)
        {
            if (sized is null)
                throw new BuildProblem(match.Index, $"an Image3D needs a fixed 3D size: [Size(w, h, d)] Image3D<T> {name};.");
            string[] dims = sized.Value.Split(',');
            if (dims.Length != 3)
                throw new BuildProblem(sized.Index, $"an Image3D's size is width, height and depth: [Size(64, 64, 32)] Image3D<T> {name};.");
            double w = Number(dims[0], sized.Index);
            double h = Number(dims[1], sized.Index + dims[0].Length + 1);
            double d = Number(dims[2], sized.Index + dims[0].Length + dims[1].Length + 2);
            if (w != System.Math.Floor(w) || h != System.Math.Floor(h) || d != System.Math.Floor(d)
                || w is < 1 or > 2048 || h is < 1 or > 2048 || d is < 1 or > 2048)
                throw new BuildProblem(sized.Index, $"a 3D size is whole texels, 1 to 2048 each way ({name} is {w} × {h} × {d}).");
            return (new ImageSize(0, (int)w, (int)h), (int)d);
        }

        if (kind == ImageKind.Texture2DArray)
        {
            if (!said.TryGetValue("Layers", out DeclaredArgument? layers) || layers is null)
                throw new BuildProblem(match.Index, $"an ImageArray needs a layer count: [Layers(n)] ImageArray<T> {name};.");
            double n = Number(layers.Value, layers.Index);
            if (n != System.Math.Floor(n) || n is < 1 or > 256)
                throw new BuildProblem(layers.Index, $"[Layers(n)] takes a whole number 1 to 256 ({name} has {n}).");
            depthOrLayers = (int)n;
        }

        if (scaled is not null)
        {
            double scale = Number(scaled.Value, scaled.Index);
            if (scale is <= 0 or > 4)
                throw new BuildProblem(scaled.Index, $"a scale is above 0 and at most 4 ({name} has {scale}).");
            return (new ImageSize((float)scale), depthOrLayers);
        }

        if (sized is null)
            return (default, depthOrLayers);
        string[] sides = sized.Value.Split(',');
        if (sides.Length != 2)
            throw new BuildProblem(sized.Index, $"an image's size is its width and height: [Size(256, 256)] Image<T> {name};.");
        double width = Number(sides[0], sized.Index), height = Number(sides[1], sized.Index + sides[0].Length + 1);
        if (width != System.Math.Floor(width) || height != System.Math.Floor(height) || width is < 1 or > 8192 || height is < 1 or > 8192)
            throw new BuildProblem(sized.Index, $"a fixed size is whole texels, 1 to 8192 each way ({name} is {width} × {height}).");
        return (new ImageSize(0, (int)width, (int)height), depthOrLayers);
    }
}
