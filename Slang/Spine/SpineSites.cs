using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// What an IDE's build watches (<see cref="SpineLoopHits"/>, <see cref="SpineBoundsHits"/>, <see cref="SpineAssertHits"/>)
/// is numbered through the plan. Each number is made a link constant named for the declaration it is in, so a library's
/// code says the same in every plan, and a loop more in one function leaves the others' code as it is.
/// </summary>
internal sealed partial class SpineSites(SpineLink link)
{
    private readonly Dictionary<string, int> _in = new(System.StringComparer.Ordinal);

    /// <summary><paramref name="text"/>, the declaration <paramref name="name"/>'s, with its sites' numbers left open, and what declares those.</summary>
    public (string Text, List<(string Name, string Declared)> Numbers) Open(string text, string name)
    {
        List<(string, string)> numbers = [];
        if (!text.Contains(SpineLoopGuards.Check, System.StringComparison.Ordinal) && !text.Contains(SpineBounds.Check + "(", System.StringComparison.Ordinal)
            && !text.Contains(SpineAsserts.Check, System.StringComparison.Ordinal))
            return (text, numbers);
        return (Site().Replace(text, m =>
        {
            int nth = _in[name] = _in.GetValueOrDefault(name, -1) + 1;
            string site = $"_spineSite_{name}_{nth}";
            numbers.Add((site, link.Open(site, uint.Parse(m.ValueSpan[..^1], CultureInfo.InvariantCulture))));
            return site;
        }), numbers);
    }

    [GeneratedRegex($@"(?<=\b(?:{SpineLoopGuards.Check}|{SpineBounds.Check}|{SpineAsserts.Check})\()\d+u(?=[,)])")]
    private static partial Regex Site();
}
