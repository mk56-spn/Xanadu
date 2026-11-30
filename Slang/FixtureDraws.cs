using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// What a fixture says about a stack's draws, for a stack whose host decides them (<see cref="FixtureNodes"/>):
/// <c>ordered.copies = 9;</c> gives the draw <c>ordered</c> its copies, as the host's jobs otherwise do;
/// <c>ordered.screen = float2(640, 360);</c> says the draw places its corners in a screen that size, in pixels, which
/// the IDE fits onto the item it previews on (the draw's vertex function and its shade are wrapped, the shade seeing
/// its pixel in that screen; their own code is untouched).
/// </summary>
internal static partial class FixtureDraws
{
    private const string Inner = "xanaduFixtured_";

    /// <summary>
    /// The fixture's <paramref name="body"/> without its draw assignments; their changes go into <paramref name="spans"/>
    /// and <paramref name="generated"/> (code to append to the source).
    /// </summary>
    public static string Take(string code, string body, int at, List<(int Start, int End, string Text)> spans, out string generated)
    {
        var copies = new Dictionary<string, string>(System.StringComparer.Ordinal);
        var screens = new Dictionary<string, string>(System.StringComparer.Ordinal);
        body = Said().Replace(body, said =>
        {
            (said.Groups["what"].Value == "copies" ? copies : screens)[said.Groups["draw"].Value] = said.Groups["value"].Value.Trim();
            return new string(' ', said.Length);
        });

        var wrapped = new StringBuilder();
        foreach (string draw in copies.Keys.Union(screens.Keys))
        {
            Match declared = Declaration().Matches(code).FirstOrDefault(m => m.Groups["name"].Value == draw && DrawAttribute().IsMatch(m.Groups["attributes"].Value))
                ?? throw new BuildProblem(at, $"the fixture sets {draw}'s draw, but the stack declares no [Draw] {draw}.");
            string attributes = declared.Groups["attributes"].Value;
            if (copies.TryGetValue(draw, out string? count))
                attributes = DrawAttribute().Replace(attributes, attribute =>
                {
                    string arguments = Copies().Replace(attribute.Groups["arguments"].Value, "");
                    return $"[Draw({arguments.TrimEnd().TrimEnd(',')}, copies: {count})]";
                });

            if (!screens.TryGetValue(draw, out string? screen))
            {
                spans.Add((declared.Groups["attributes"].Index, declared.Groups["attributes"].Index + declared.Groups["attributes"].Length, attributes));
                continue;
            }

            // The draw's own function keeps its body under another name; the draw is a wrapper fitting its screen onto the
            // item, and its shade one that hands the shade its pixel back in that screen (clips and cuts are in it too).
            Match shade = Shade().Match(attributes);
            if (!shade.Success)
                throw new BuildProblem(at, $"the fixture fits {draw}'s screen, but its [Draw] names no shade:.");
            string fitted = $"{Inner}{draw}_{shade.Groups["name"].Value}";
            attributes = attributes[..shade.Groups["name"].Index] + fitted + attributes[(shade.Groups["name"].Index + shade.Groups["name"].Length)..];
            spans.Add((declared.Groups["attributes"].Index, declared.Index + declared.Length, $"ItemVertex {Inner}{draw}("));
            wrapped.Append($$"""
                float4 {{fitted}}(ItemInput i)
                {
                    i.pixel = (i.pixel - i.rest.corner) * ({{screen}}) / i.rest.size;
                    return {{shade.Groups["name"].Value}}(i);
                }
                {{attributes.Trim()}}
                ItemVertex {{draw}}(ItemVertex v)
                {
                    ItemVertex xanaduFitted = {{Inner}}{{draw}}(v);
                    xanaduFitted.position = v.rest.corner + xanaduFitted.position * v.rest.size / ({{screen}});
                    return xanaduFitted;
                }

                """);
        }

        generated = wrapped.Length == 0 ? "" : $"\n#line 1 \"fixture (generated)\"\n{wrapped}";
        return body;
    }

    [GeneratedRegex(@"(?<![\w.])(?<draw>[A-Za-z_]\w*)\s*\.\s*(?<what>copies|screen)\s*=(?!=)\s*(?<value>[^;]+);")]
    private static partial Regex Said();

    [GeneratedRegex(@"(?<attributes>(?:\[\s*\w+\s*(?:\([^\]]*\))?\s*\]\s*)+)ItemVertex\s+(?<name>\w+)\s*\(")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"\[\s*Draw\s*\((?<arguments>[^\]]*)\)\s*\]")]
    private static partial Regex DrawAttribute();

    [GeneratedRegex(@"\bshade\s*:\s*(?<name>\w+)")]
    private static partial Regex Shade();

    [GeneratedRegex(@",?\s*copies\s*:\s*[^,\)]+")]
    private static partial Regex Copies();
}
