using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// What an IDE's build watches (<see cref="SpineLoopHits"/>, <see cref="SpineBoundsHits"/>, <see cref="SpineAssertHits"/>)
/// is numbered through the plan. In the code a site is instead the place its declaration keeps in every world
/// (<see cref="SpinePlaces.Site"/>) and which of the declaration's it is, so a library's code says the same in every
/// plan; a hit finds the plan's number in a table (<see cref="SpineTables.Sites"/>).
/// </summary>
internal sealed partial class SpineSites
{
    /// <summary>A site's number from its place and count: what a hit reports.</summary>
    public const string Number = "_spineSiteNumber";

    private readonly HashSet<string> _taken = new(System.StringComparer.Ordinal);
    private readonly SortedDictionary<int, uint> _found = [];
    private bool _closed;

    public static string Header => $"uint {Number}(uint site) {{ return {SpineTables.Sites}()[site >> 16u] + (site & 0xFFFFu); }}\n";

    /// <summary><paramref name="text"/>, the declaration <paramref name="name"/>'s, with its sites said by their places.</summary>
    public string Open(string text, string name)
    {
        if (!text.Contains(SpineLoopGuards.Check, System.StringComparison.Ordinal) && !text.Contains(SpineBounds.Check + "(", System.StringComparison.Ordinal)
            && !text.Contains(SpineAsserts.Check, System.StringComparison.Ordinal))
            return text;
        var first = new Dictionary<string, (int Place, uint Number)>();
        return Site().Replace(text, m =>
        {
            uint number = uint.Parse(m.Groups["n"].ValueSpan, CultureInfo.InvariantCulture);
            string check = m.Groups["check"].Value;
            if (!first.TryGetValue(check, out (int Place, uint Number) from))
            {
                if (_closed)
                    throw new System.InvalidOperationException($"Spine: {name} has a watched site the setup pass has no number for");
                string site = $"{check}_{name}"; // Overloads have a name in common: each has its own place.
                for (int nth = 1; !_taken.Add(site); nth++)
                    site = $"{check}{nth}_{name}";
                first[check] = from = (SpinePlaces.Here.Site(site), number);
                _found[from.Place] = number;
            }
            return $"{check}(0x{((uint)from.Place << 16) + (number - from.Number):X}u";
        });
    }

    /// <summary>What the setup pass writes: the plan's number of each place's first site. No declaration may have sites after it.</summary>
    public string Fill()
    {
        _closed = true;
        return _found.Count == 0 ? "" : $"    {{ uint* at = {SpineTables.Sites}(); {string.Concat(_found.Select(f => $"at[{f.Key}] = {f.Value}u; "))}}}\n";
    }

    [GeneratedRegex($@"\b(?<check>{SpineLoopGuards.Check}|{SpineBounds.Check}|{SpineAsserts.Check})\((?<n>\d+)u(?=[,)])")]
    private static partial Regex Site();
}
