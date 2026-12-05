using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Xanadu.Slang;

/// <summary>
/// The colour half of the probe nodes (<see cref="ProbeNodes"/>): what a shade paints over time, which catches motion
/// that never reaches a corner (a stripe sliding inside a shade). A generated pass per shade (the stack's own
/// <c>shade</c>, then each draw's whose look returns one colour, a lane per copy) runs it at <see cref="Points"/>
/// places on the probe's quad (<c>probeInput</c>) at every sample time of the window, into the shared
/// <see cref="List"/>: <c>[(lane × samples + sample) × points + point]</c>; <see cref="Count"/> says how many lanes.
/// </summary>
public static class ColourProbes
{
    public const string List = "xanaduProbeColours", Count = "xanaduColourLanes";

    /// <summary>Places a lane is looked at.</summary>
    public const int Points = 4;

    /// <summary>A shade that can be probed: its function, what it is passed, and its lanes.</summary>
    private readonly record struct Shaded(string Label, string Function, string Arguments, long First, long Copies, bool Draw);

    /// <summary>What each colour lane stands for in <paramref name="source"/>, in order (<c>shade</c>, <c>look 3</c>).</summary>
    public static string[] Labels(string source) =>
        [.. Lanes(source, XsStack.Plan(source)).SelectMany(shaded => shaded.Copies == 1 && !shaded.Draw
            ? [shaded.Label]
            : Enumerable.Range(0, (int)shaded.Copies).Select(c => $"{shaded.Label} {c}"))];

    /// <summary>The colour systems with their lists, each after <paramref name="last"/> and then the one before it.</summary>
    public static string Of(string source, StackBuild? build, ref string last)
    {
        var systems = new StringBuilder($"[Shared] list float4 {List}[{ProbeNodes.Lanes * ProbeNodes.Samples * Points}];\n[Shared] resource uint {Count};\n");
        List<Shaded> lanes = Lanes(source, build);
        long total = lanes.Count == 0 ? 0 : Math.Min(lanes[^1].First + lanes[^1].Copies, ProbeNodes.Lanes);
        if (lanes.Count == 0)
        {
            systems.Append($"system xanaduColour_none after {last} once writes {Count} {{ {Count} = 0; }}\n");
            last = "xanaduColour_none";
        }

        foreach (Shaded shaded in lanes)
        {
            string name = $"xanaduColour_{shaded.Function}";
            int samples = ProbeNodes.Samples;
            systems.Append($$"""
                system {{name}} after {{last}} each t < {{shaded.Copies * samples * Points}} writes {{List}}, {{Count}}
                {
                    uint c = t / {{samples * Points}}, s = (t / {{Points}}) % {{samples}}, p = t % {{Points}}, lane = {{shaded.First}} + c;
                    if (t == 0)
                        {{Count}} = {{total}};
                    if (lane >= {{ProbeNodes.Lanes}})
                        return;
                    copy = c;
                    probeClock({{ProbeNodes.Window}}, float(s) / {{samples - 1}});
                    ItemInput i = probeInput(p);
                    {{List}}[(lane * {{samples}} + s) * {{Points}} + p] = float4({{shaded.Function}}({{shaded.Arguments}}));
                }

                """);
            last = name;
        }

        return systems.ToString();
    }

    /// <summary>The stack's shade, then each probed draw whose shade returns one colour, each with its first lane.</summary>
    private static List<Shaded> Lanes(string source, StackBuild? build)
    {
        var lanes = new List<Shaded>();
        long next = 0;
        if (ShadeSignature.Arguments(source, out _) is { } own)
            lanes.Add(new Shaded("shade", "shade", own, next++, 1, false));
        if (build is null)
            return lanes;
        foreach ((BuildPass draw, _, long copies) in ProbeNodes.Probed(build))
        {
            (_, _, string? shade, DrawOutput[] outputs) = draw.Draw!.Value;
            if (shade is null || outputs is not [{ Field: null }] || lanes.Exists(had => had.Function == shade) || next >= ProbeNodes.Lanes)
                continue;
            // A draw's look takes the item's input as it is: it is generated, so its words aren't in the code.
            lanes.Add(new Shaded(shade, shade, "i", next, copies, true));
            next += copies;
        }

        return lanes;
    }
}
