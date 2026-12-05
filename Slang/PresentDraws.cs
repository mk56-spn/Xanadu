using System.Globalization;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>
/// What a <c>present(colour[, depth]);</c> draw (<see cref="XsPresent"/>) reads over the item's box: a box-sized image
/// one texel for pixel, a scaled or fixed one stretched over the box (the colour <c>filtered</c>, the depth nearest).
/// </summary>
public static class PresentDraws
{
    /// <summary>The label the generated draws' lines carry in Slang's errors.</summary>
    public const string Label = "present (generated)";

    /// <summary>The colour a present's shade (taking <c>i</c> and <c>canvas</c>) shows at its pixel, whatever the image's size.</summary>
    internal static string Read(BuildImage colour) => colour switch
    {
        { Screen: true, Size.Box: true } => $"{colour.Name}[uint2(i.pixel)]",
        { Screen: true } => $"filtered({colour.Name}, i.screenUv * {Extent(colour)}, {Extent(colour)})",
        { Size.Box: true } => $"{colour.Name}[group.pixel]",
        _ => $"filtered({colour.Name}, (float2(group.pixel) + 0.5) * {Extent(colour)} / canvas.size, {Extent(colour)})",
    };

    /// <summary>The depth a present's shade writes at its pixel.</summary>
    internal static string Far(BuildImage depth) => depth switch
    {
        { Screen: true, Size.Box: true } => $"{depth.Name}[uint2(i.pixel)]",
        { Screen: true } => $"{depth.Name}[uint2(i.screenUv * {Extent(depth)})]",
        { Size.Box: true } => $"{depth.Name}[group.pixel]",
        _ => $"{depth.Name}[uint2((float2(group.pixel) + 0.5) * {Extent(depth)} / canvas.size)]",
    };

    /// <summary>The helpers a present's shade needs: the size of a scaled screen image, asked of its texture.</summary>
    internal static string Sizes(params BuildImage?[] shown) => string.Concat(shown.Where(image => image is { Screen: true, Size: { Box: false, Fixed: false } })
        .Select(image => $"float2 {image!.Name}_extent() {{ uint w, h; {image.Name}.GetDimensions(w, h); return float2(w, h); }}\n"));

    /// <summary>
    /// The texels an image covers, in the draw's shade: fixed, or the box (its <c>canvas.size</c>) scaled and rounded up;
    /// a scaled <c>[Shared]</c> one, the screen's scaled, asks its texture.
    /// </summary>
    private static string Extent(BuildImage image) => image.Size.Fixed
        ? $"float2({image.Size.Width}, {image.Size.Height})"
        : image.Screen
            ? $"{image.Name}_extent()"
            : $"max(ceil(canvas.size * {image.Size.Scale.ToString("R", CultureInfo.InvariantCulture)}), 1.0)";
}
