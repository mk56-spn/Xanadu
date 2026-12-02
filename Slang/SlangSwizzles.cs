using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// What comes after a vector's dot: its components (x y z w, and r g b a from three wide on) and swizzles, sized to
/// the vector (a float2 has no z) and typed by their length (<c>.rgb</c> on a float4 is a float3). The list shows the
/// components and the swizzles most code uses; any other a vector can take is offered once it is typed
/// (<see cref="Typed"/>), and every one is known for walking a chain on (<c>p.zx.y</c>).
/// </summary>
public sealed partial class SlangSwizzles
{
    private static readonly string[] Axes = ["x", "y", "z", "w"], Channels = ["r", "g", "b", "a"];

    /// <summary>The swizzles listed before anything is typed, where the vector is wide enough for them.</summary>
    private static readonly string[] Common = ["xy", "yx", "xz", "yz", "zw", "xyz", "rgb", "rg", "ba"];

    [GeneratedRegex(@"^(float|int|uint|half|double|bool)([234])$")]
    private static partial Regex VectorName();

    private readonly string _element;
    private readonly int _width;

    private SlangSwizzles(string element, int width)
    {
        (_element, _width) = (element, width);
        foreach (string name in All())
            Types[name] = TypeOf(name);
        foreach (string axis in Axes[.._width])
            Members.Add(Member(axis));
        if (_width >= 3)
        {
            foreach (string channel in Channels[.._width])
                Members.Add(Member(channel));
        }

        foreach (string swizzle in Common.Where(Fits))
            Members.Add(Member(swizzle));
        Members.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The vector's listed members: components and common swizzles.</summary>
    public List<Completion> Members { get; } = [];

    /// <summary>Every member's type, each swizzle the vector can take included.</summary>
    public Dictionary<string, string> Types { get; } = new(StringComparer.Ordinal);

    /// <summary>What a vector type has (an alias already resolved: colour is float4); null for anything that isn't one.</summary>
    public static SlangSwizzles? Of(string type) =>
        VectorName().Match(type) is { Success: true } match ? new SlangSwizzles(match.Groups[1].Value, match.Groups[2].Value[0] - '0') : null;

    /// <summary>
    /// From two letters typed, the swizzles the list doesn't show that start with them: the typed one itself and it one
    /// letter longer (zx → zx, zxy, zxw…), so a whole swizzle typed still has somewhere to go.
    /// </summary>
    public IEnumerable<Completion> Typed(string typed)
    {
        if (typed.Length < 2 || !Fits(typed))
            yield break;
        foreach (string name in (string[])[typed, .. Axes.Concat(Channels).Select(next => typed + next)])
        {
            if (Fits(name) && !Members.Exists(member => member.Name == name))
                yield return Member(name);
        }
    }

    private Completion Member(string name)
    {
        string set = name.All(c => "xyzw".Contains(c)) ? "position" : "colour channel";
        string doc = name.Length == 1
            ? $"Component {Index(name[0]) + 1} of {_width}{(set == "colour channel" ? ", as a colour channel" : "")}."
            : $"Components {string.Join(", ", name.Select(c => Index(c) + 1))} of {_width}, as a {TypeOf(name)} ({set} letters).";
        return new Completion(name, CompletionKind.Field, TypeOf(name), Doc: doc);
    }

    private string TypeOf(string name) => name.Length == 1 ? _element : _element + name.Length;

    /// <summary>One to four letters, all positions or all colour channels, none past the vector's width.</summary>
    private bool Fits(string name) =>
        name.Length is >= 1 and <= 4
        && (name.All(c => Array.IndexOf(Axes, c.ToString()) is >= 0 and var i && i < _width)
            || (_width >= 3 && name.All(c => Array.IndexOf(Channels, c.ToString()) is >= 0 and var i && i < _width)));

    private static int Index(char c) => "xyzw".IndexOf(c) is >= 0 and var axis ? axis : "rgba".IndexOf(c);

    /// <summary>Every swizzle the vector takes, one to four letters long.</summary>
    private IEnumerable<string> All()
    {
        foreach (string[] set in _width >= 3 ? [Axes, Channels] : new[] { Axes })
        {
            IEnumerable<string> lengthOne = set[.._width];
            List<string> level = [.. lengthOne];
            for (int length = 1; length <= 4; length++)
            {
                foreach (string name in level)
                    yield return name;
                level = [.. level.SelectMany(name => lengthOne.Select(next => name + next))];
            }
        }
    }
}
