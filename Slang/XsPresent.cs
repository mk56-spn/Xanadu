using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// <c>present(shown[, depth]) [when v];</c>: a generated draw covering the item's box with the image (and its depth),
/// whatever the image's size (<see cref="PresentDraws"/>'s lookups).
/// </summary>
internal static class XsPresent
{
    /// <summary>The draw's text appended to <paramref name="text"/>, its pass to <paramref name="passes"/>; its step.</summary>
    public static BuildStep Lower(UseItem use, int at, string label, List<BuildImage> images, List<BuildPass> passes, StringBuilder text)
    {
        (string shown, string? far) = use.Arguments switch
        {
            [string one] => (one, null),
            [string one, string two] => (one, two),
            _ => ("", null),
        };
        int colour = images.FindIndex(image => image.Name == shown && image.Type is "float4");
        if (colour < 0 || (far is not null && !images.Any(image => image.Name == far && image.Type is "float")))
            throw new XsError(label, use.Line, "present shows a float4 image of the stack, and a float image's depth if given: present(shown); or present(shown, depth);");
        BuildImage colourImage = images[colour];
        BuildImage? depthImage = far is null ? null : images.First(image => image.Name == far);
        string name = far is null ? $"present_{shown}" : $"present_{shown}_{far}";
        text.Append($"\n#line 1 \"{PresentDraws.Label}\"\n");
        int start = text.Length;
        text.Append(PresentDraws.Sizes(colourImage, depthImage)).Append($"ItemVertex {name}(ItemVertex v) {{ return v; }}\n");
        if (depthImage is null)
            text.Append($"float4 {name}_look(ItemInput i, Canvas canvas) {{ return {PresentDraws.Read(colourImage)}; }}\n");
        else
        {
            // A pixel with no colour writes no depth either.
            text.Append($"struct {name}_texel {{ float4 shown; float far : SV_Depth; }};\n")
                .Append($"{name}_texel {name}_look(ItemInput i, Canvas canvas) {{ {name}_texel o; o.shown = {PresentDraws.Read(colourImage)};")
                .Append($" if (o.shown.a <= 0.0) discard; o.far = {PresentDraws.Far(depthImage)}; return o; }}\n");
        }

        BuildStep step = XsCompute.When(new BuildDraw(at, passes.Count, [BuildDraw.Frame]), use.When, at);
        passes.Add(new BuildPass(name, 1, null, null, [], start, start)
        {
            Draw = (1, 1, name + "_look", [new DrawOutput(far is null ? null : "shown", "float4")]),
            DepthField = far is null ? null : "far",
            CoversBox = true,
        });
        return step;
    }
}
