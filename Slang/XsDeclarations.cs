using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>XSlang's buffer and image declarations lowered into plan entries (<see cref="BuildBuffer"/>, <see cref="BuildImage"/>).</summary>
internal static class XsDeclarations
{
    /// <summary>
    /// A declaration with its attributes blanked, lines kept: the parser has read them into the item, and Slang (and
    /// the old path's reading) must not see them.
    /// </summary>
    public static string Bare(XsFile file, Item item)
    {
        int k = 0, depth = 0;
        while (file.Tokens[k].Start < item.At.Start)
            k++;
        while (k < file.Tokens.Count && (depth > 0 || file.Tokens[k].Is("[")))
        {
            depth += file.Tokens[k].Is("[") ? 1 : file.Tokens[k].Is("]") ? -1 : 0;
            k++;
        }

        int keyword = file.Tokens[k].Start;
        return Emit.Blank(file.Text[item.At.Start..keyword]) + file.Text[keyword..item.At.End];
    }

    /// <summary>A list (its rows), a resource (one row, read by its plain name), an inbox (the host's rows, or a scalar <c>[Screen]</c>) or an outbox (rows the host reads back) as the plan's buffer.</summary>
    public static BuildBuffer Buffer(Declaration declared, int start, int end, BuildConstants constants, IReadOnlySet<string>? screens,
        Func<Item, string> label)
    {
        if (declared is ResourceItem resource)
            return new BuildBuffer(declared.Name, declared.Type, 1, false, start, end, Shared: resource.Shared, Stored: true);
        if (declared is OutboxItem { HostSized: true })
            return new BuildBuffer(declared.Name, declared.Type, 0, false, start, end, Reported: true);
        if (declared is OutboxItem { Size: null })
            return new BuildBuffer(declared.Name, declared.Type, 1, false, start, end, Stored: true, Reported: true);
        if (declared is InboxItem { Size: null } && screens?.Contains(declared.Name) == true)
            return new BuildBuffer(declared.Name, declared.Type, 1, false, start, end, Host: true, Stored: true);
        if (declared is InboxItem { Size: null })
            return new BuildBuffer(declared.Name, declared.Type, 0, false, start, end, Host: true);
        if (declared is InboxItem { Size: { } most } inbox)
        {
            BuildValue rows = BuildPasses.Evaluate(BuildPasses.ParseAt(most, start), start, constants.Of);
            return rows is { Whole: true, Long: >= 1 }
                ? new BuildBuffer(inbox.Name, inbox.Type, rows.Long, false, start, end, Host: true)
                : throw new XsError(label(inbox), inbox.Line, $"an inbox holds a whole number of rows, at least 1 ({inbox.Name} has {rows})");
        }

        if (declared is ListItem { Size: null, History: null } sized)
            return new BuildBuffer(declared.Name, declared.Type, 0, false, start, end, Host: sized.Host);
        if (declared is ListItem { History: not null })
            return new BuildBuffer(declared.Name, declared.Type, 1, false, start, end);   // XsHistory.Lists sizes it from its source
        string written = declared is OutboxItem outbox ? outbox.Size! : ((ListItem)declared).Size!;
        BuildValue size = BuildPasses.Evaluate(BuildPasses.ParseAt(written, start), start, constants.Of);
        if (!size.Whole || size.Long < 1)
            throw new XsError(label(declared), declared.Line, $"a list's size is a whole number of rows, at least 1 ({declared.Name} has {size})");
        return new BuildBuffer(declared.Name, declared.Type, size.Long, false, start, end, Shared: declared is ListItem { Shared: true } or OutboxItem { Shared: true },
            Host: declared is ListItem { Host: true }, Cached: declared is ListItem { Cached: true }, Reported: declared is OutboxItem);
    }

    /// <summary>
    /// A shared image is the frame's and a view the canvas again: both read at the screen's pixels, <c>px.screenPixel</c>.
    /// A <c>[Depth]</c> image is a hardware depth (<c>d32f</c>), starting at 1, the draws' own.
    /// </summary>
    public static BuildImage Image(ImageItem image, int start, int end, BuildConstants constants, Func<Item, string> label)
    {
        if (image.Depth && image.Type != "float")
            throw new XsError(label(image), image.Line, $"a [Depth] image holds one float a texel: [Depth] image float {image.Name};");
        if (image.Depth && (image.View || image.Life == XSlang.ImageLife.Shared))
            throw new XsError(label(image), image.Line, $"{image.Name} is [Depth], the draws' own, so it isn't the frame's: not [Shared] or [View]");
        string format = image.Depth ? "d32f"
            : Texel.Of(image.Type, image.View ? "Compact" : image.Texel is { } texel ? char.ToUpperInvariant(texel[0]) + texel[1..] : null)?.Format
              ?? throw new XsError("", image.Line, $"an image holds {string.Join(", ", Texel.Types)}; not {image.Type}");
        float clear = image.Clear is { } written ? (float)BuildPasses.Evaluate(BuildPasses.ParseAt(written, start), start, constants.Of).Number : image.Depth ? 1 : 0;
        ImageLife life = image.Life switch
        {
            XSlang.ImageLife.Cached => ImageLife.Cached,
            XSlang.ImageLife.Kept => ImageLife.Kept,
            _ => ImageLife.Frame,
        };
        return new BuildImage(image.Name, format, image.Type, clear, start, end, life, Size: SizeOf(image, start, constants, label),
            Shared: image.Life == XSlang.ImageLife.Shared, View: image.View, Depth: image.Depth);
    }

    /// <summary>The images with each <c>previous</c> made its source's history.</summary>
    public static void Link(XsProgram program, List<BuildImage> images, Func<Item, string> label)
    {
        foreach (ImageItem image in program.Items.OfType<ImageItem>().Where(image => image.Previous is not null))
        {
            int k = images.FindIndex(declared => declared.Name == image.Name);
            int source = images.FindIndex(declared => declared.Name == image.Previous);
            BuildImage of = images[source];
            if (of.Life != ImageLife.Frame)
                throw new XsError(label(image), image.Line, $"{of.Name} is {of.Life.ToString().ToLowerInvariant()}: it holds last frame's texels already, so it needs no previous");
            if (image.Type != of.Type)
                throw new XsError(label(image), image.Line, $"{of.Name} holds {of.Type}, so {image.Name} does too");
            images[k] = images[k] with { Life = ImageLife.History, Source = source, Format = of.Format };
        }
    }

    /// <summary>The box's (default), the box's scaled, or a fixed size.</summary>
    private static ImageSize SizeOf(ImageItem image, int start, BuildConstants constants, Func<Item, string> label)
    {
        BuildValue Of(string written) => BuildPasses.Evaluate(BuildPasses.ParseAt(written, start), start, constants.Of);
        if (image.Scale is { } scale)
            return Of(scale) is { Number: > 0 } by
                ? new ImageSize(Scale: (float)by.Number)
                : throw new XsError(label(image), image.Line, $"{image.Name} is the box's size times a number above 0, not {scale}");
        if (image is { Width: { } width, Height: { } height })
            return (Of(width), Of(height)) is ({ Whole: true, Long: >= 1 } w, { Whole: true, Long: >= 1 } h)
                ? new ImageSize(Width: (int)w.Long, Height: (int)h.Long)
                : throw new XsError(label(image), image.Line, $"{image.Name}'s size is whole numbers of texels, at least 1 ({width}, {height})");
        return default;
    }
}
