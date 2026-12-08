using System;
using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>Reads and validates image and depth target lists for draw and present calls in schedules.</summary>
internal static class ScheduleTargets
{
    public static (int[] Targets, int Depth) Read(BuildTokens tokens, BuildPass pass, BuildToken first,
        IReadOnlyList<BuildImage> images, Func<string, string?, int> findImage)
    {
        (_, _, string? shade, DrawOutput[] outputs) = pass.Draw!.Value;
        int[] targets;
        int depth = -1;
        if (outputs.Length == 0)
        {
            if (tokens.Peek.Text == "frame")
                throw new BuildProblem(tokens.Peek.Index, $"{pass.Name} is a depth-only draw; pass a [Depth] Image<float> instead of frame.");
            if (tokens.Take("depth")) tokens.Expect(":");
            targets = [];
            depth = ReadImage(tokens, $"{pass.Name}'s depth", ["d32f", "d24s8"], images, findImage, drawTarget: true);
        }
        else if (tokens.Peek.Text == "frame")
        {
            if (outputs is not [{ Type: "float4" }])
                throw new BuildProblem(tokens.Peek.Index, $"{shade} writes {outputs.Length} images; only one colour (float4, and maybe a depth) can be drawn onto the frame.");
            tokens.Next();
            targets = [BuildDraw.Frame];
        }
        else
        {
            targets = new int[outputs.Length];
            for (int k = 0; k < outputs.Length; k++)
            {
                if (k > 0) tokens.Expect(",");
                targets[k] = ReadImage(tokens, outputs[k].For(shade!), outputs[k].Formats, images, findImage, drawTarget: true);
                if (k > 0 && images[targets[k]].Size != images[targets[0]].Size)
                    throw new BuildProblem(first.Index, $"{pass.Name} draws into {images[targets[0]].Name} and {images[targets[k]].Name}, which have different sizes; all targets of one draw must share one size.");
            }
            if (tokens.Is(","))
            {
                bool namedDepth = tokens.PeekAt(1).Text == "depth" && tokens.PeekAt(2).Text == ":";
                bool depthImg = !namedDepth && images.Any(im => im.Name == tokens.PeekAt(1).Text && im.Format is "d32f" or "d24s8");
                if (namedDepth || depthImg)
                {
                    tokens.Next();
                    if (namedDepth) { tokens.Next(); tokens.Expect(":"); }
                    depth = ReadImage(tokens, $"{pass.Name}'s depth", ["d32f", "d24s8"], images, findImage, drawTarget: true);
                    if (images[depth].Size != images[targets[0]].Size)
                        throw new BuildProblem(first.Index, $"{pass.Name} draws into {images[targets[0]].Name} and {images[depth].Name}, which have different sizes; all targets of one draw must share one size.");
                }
            }
        }
        return (targets, depth);
    }

    public static int ReadImage(BuildTokens tokens, string what, string[] formats, IReadOnlyList<BuildImage> images,
        Func<string, string?, int> findImage, bool drawTarget = false)
    {
        BuildToken given = tokens.Peek;
        string name = tokens.ExpectName();
        string? part = tokens.Take(".") ? tokens.ExpectName() : null;
        string shown = part is null ? name : $"{name}.{part}";
        int image = findImage(name, part);
        if (image < 0)
            throw new BuildProblem(given.Index, $"{what}: {shown} isn't an Image this graph declares.");
        if (!formats.Contains(images[image].Format))
        {
            string expected = formats is ["d32f", ..] ? "a [Depth] or [DepthStencil] Image<float>" : $"an Image<{Texel.Named(formats[0])?.Type}>";
            throw new BuildProblem(given.Index, $"{what} is {expected}; {shown} is {Describe(images[image])}.");
        }
        if (drawTarget && images[image].View)
            throw new BuildProblem(given.Index, $"{what}: {shown} is a [View], drawn by the host from the canvas; nothing in the graph writes it.");
        if (drawTarget && images[image].Shared)
            throw new BuildProblem(given.Index, $"{what}: a draw renders over the item's box, and {shown} is [Shared], the screen's; write it from a [Pixels] pass at i.pixel.");
        return image;
    }

    private static string Describe(BuildImage image) => image.Depth ? "a [Depth] Image<float>"
        : Texel.All.FirstOrDefault(texel => texel.Format == image.Format && texel.Type == image.Type) is { Precision: { } precision }
            ? $"a [{precision}] Image<{image.Type}>"
            : $"an Image<{image.Type}>";
}
