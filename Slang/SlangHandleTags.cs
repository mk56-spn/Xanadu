using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>What a handle on the preview does to the value it is bound to.</summary>
public enum HandleKind
{
    /// <summary>A <c>float</c> distance from the centre (a circle's radius): a dot on the shape's right, dragged out or in.</summary>
    Radius,
    /// <summary>A <c>float2</c> whole width and height (a box's size): grips on the right edge, the bottom edge and the corner.</summary>
    Size,
    /// <summary>A <c>float2</c> half width and height (an ellipse's radii): the same grips, the value half as big.</summary>
    Half,
    /// <summary>A <c>float</c> corner rounding: a dot on the top edge, dragged in from the corner.</summary>
    Corner,
    /// <summary>A <c>float2</c> place in the shape's own space (a line's ends): a dot at it.</summary>
    Point,
    /// <summary>A placement's <c>float2</c> offset: the shape's body and a square at its centre.</summary>
    Move,
    /// <summary>A placement's <c>float</c> angle in radians: a dot at the end of an arm, swung round the centre.</summary>
    Turn,
    /// <summary>A placement's <c>float</c> scale factor: a square out on the diagonal, pulled away from the centre or in.</summary>
    Scale,
    /// <summary>A step's <c>bool</c> (mirrored's x): a switch on the preview's strip, not a handle (<see cref="SlangShapeSwitches"/>).</summary>
    Flag,
    /// <summary>
    /// A <c>float</c> half angle in radians either side of the tag's direction (a pie's opening, an arc's gap): a dot on the
    /// shape's edge that far round, dragged round the centre.
    /// </summary>
    Angle,
    /// <summary>A <c>float</c> band centred on the edge (a stroke, a ring's thickness): a dot half of it out from the edge on the right.</summary>
    Width,
    /// <summary>A <c>float</c> distance out from the edge (grown, hollowed, a halo): a dot that far out from the edge on the right.</summary>
    Reach,
    /// <summary>A <c>float</c> 0 to 1 (a star's sharpness): a dot that far along an arm from the centre to the edge, the tag's way.</summary>
    Ratio,
    /// <summary>A <c>float</c> distance from the centre along the tag's way (a moon's bite, a vesica's circles): a dot there.</summary>
    Offset,
    /// <summary>A <c>float</c> whole length along the tag's way, centred (a parallelogram's width, a spike's height): a dot at its half.</summary>
    Span,
    /// <summary>A step's <c>float</c> radius its copies sit on (repeated's): a dot on the first copy's centre.</summary>
    Ring,
    /// <summary>A step's <c>float</c> or <c>float2</c> distance between copies (tiled's): a dot on the next copy over on the diagonal.</summary>
    Spacing,
    /// <summary>A whole number of things (a polygon's sides, repeated's copies): no dot; read by the steps that need it.</summary>
    Count,
    /// <summary>A join's <c>float</c> blend radius (<c>melted</c>, <c>meltedAnd</c>, <c>meltedMinus</c>): a dot out from the edge.</summary>
    Blend,
    /// <summary>A draw step's <c>float</c> edge softness (<c>filled</c>, <c>stroked</c>, <c>outlined</c>): a dot out from the bottom edge.</summary>
    Soft,
}

/// <summary>
/// One <c>/// @handle parameter kind</c> tag: a constructor's or a method's parameter, and what its
/// handle does. A flag also gives its default and its switch's label: <c>@handle x flag true MIRROR X</c>;
/// an angle, span, offset or ratio names its way (and optionally an edge or range): <c>@handle gap angle down</c>,
/// <c>@handle top span right top</c>, <c>@handle power ratio up 1 12</c>; a relative radius or line width names
/// the parameter(s) it sits on: <c>@handle bite radius offset</c>, <c>@handle width width a b</c>.
/// </summary>
public readonly record struct HandleTag(string Parameter, HandleKind Kind, bool On = false, string Label = "")
{
    /// <summary>The words of <see cref="Label"/> separated by spaces.</summary>
    public string[] Words => string.IsNullOrWhiteSpace(Label) ? [] : Label.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The way an angle, ratio, offset or span is measured from, in the shape's own space (y down), from the tag's first word.</summary>
    public Vector2 Toward => Direction(Words.Length > 0 ? Words[0] : "", new Vector2(0, -1));

    /// <summary>An optional edge of the shape's box (<c>top</c>, <c>bottom</c>, <c>left</c>, <c>right</c>) from the tag's second word.</summary>
    public Vector2 Edge => Words.Length > 1 ? Direction(Words[1], Vector2.Zero) : Vector2.Zero;

    /// <summary>A ratio's min and max from its second and third words (default 0 to 1).</summary>
    public Vector2 Range => Words.Length >= 3
        && float.TryParse(Words[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float min)
        && float.TryParse(Words[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float max)
        && max > min
            ? new Vector2(min, max)
            : new Vector2(0, 1);

    /// <summary>The parameter a relative radius is centred on (<c>@handle bite radius offset</c>), or null.</summary>
    public string? Reference => Kind == HandleKind.Radius && Words.Length > 0 ? Words[0] : null;

    /// <summary>The point parameters a line-relative width sits on (<c>@handle width width a b</c>); empty for a shape-edge width.</summary>
    public string[] Points => Kind == HandleKind.Width ? Words : [];

    private static Vector2 Direction(string word, Vector2 fallback) => word switch
    {
        "up" or "top" => new Vector2(0, -1),
        "down" or "bottom" => new Vector2(0, 1),
        "left" => new Vector2(-1, 0),
        "right" => new Vector2(1, 0),
        _ => fallback,
    };
}

/// <summary>
/// The library's handle tags. A shape struct tags its constructor's parameters
/// (<c>/// @handle radius radius</c> on <c>Circle</c>), a placement method its own
/// (<c>/// @handle offset move</c> on <c>moved</c>), in the doc comment over the
/// declaration as <c>@cost</c> is. Which structs are shapes (implement <c>IShape</c>)
/// comes along: every shape can be moved, turned and scaled, tagged or not.
/// </summary>
public sealed partial class SlangHandleTags
{
    private readonly Dictionary<string, List<HandleTag>> _tags = [];
    private readonly HashSet<string> _shapes = [];

    [GeneratedRegex(@"^\s*///\s*@handle\s+(\w+)\s+(\w+)(?:\s+(true|false))?(?:\s+(.*?))?\s*$")]
    private static partial Regex Tag();

    [GeneratedRegex(@"^\s*public\s+struct\s+(\w+)\s*:\s*([^{]*)")]
    private static partial Regex Struct();

    [GeneratedRegex(@"^\s*(?:\[[^\]]+\]\s*)*public\s+(?:static\s+)?[\w<>:, ]+?\s+(\w+)\s*(?:<[^>()]*>)?\s*\(")]
    private static partial Regex Method();

    [GeneratedRegex(@"\bIShape\b")]
    private static partial Regex ShapeInterface();

    /// <summary>The tags read from every source given.</summary>
    public static SlangHandleTags FromSources(IEnumerable<string> sources)
    {
        var tags = new SlangHandleTags();
        foreach (string source in sources)
            tags.Read(source);
        return tags;
    }

    /// <summary>Whether a struct of this name is a shape.</summary>
    public bool IsShape(string name) => _shapes.Contains(name);

    /// <summary>The tags on a struct (its constructor's) or a method; empty for one with none.</summary>
    public IReadOnlyList<HandleTag> Of(string name) => _tags.TryGetValue(name, out List<HandleTag>? found) ? found : [];

    /// <summary>Every step whose parameters are switches, with its flags in parameter order (mirrored: x, y).</summary>
    public IEnumerable<(string Method, IReadOnlyList<HandleTag> Flags)> Switches()
    {
        foreach ((string name, List<HandleTag> tags) in _tags)
        {
            if (!_shapes.Contains(name) && tags.Exists(tag => tag.Kind == HandleKind.Flag))
                yield return (name, tags.FindAll(tag => tag.Kind == HandleKind.Flag));
        }
    }

    /// <summary>The placement method whose tag is <paramref name="kind"/> (<c>moved</c> for Move), or null.</summary>
    public string? MethodFor(HandleKind kind)
    {
        foreach ((string name, List<HandleTag> tags) in _tags)
        {
            if (!_shapes.Contains(name) && tags.Exists(tag => tag.Kind == kind))
                return name;
        }

        return null;
    }

    private void Read(string source)
    {
        List<HandleTag> pending = [];
        foreach (string line in source.Split('\n'))
        {
            Match tag = Tag().Match(line);
            if (tag.Success)
            {
                if (Enum.TryParse(tag.Groups[2].Value, ignoreCase: true, out HandleKind kind))
                    pending.Add(new HandleTag(tag.Groups[1].Value, kind, tag.Groups[3].Value == "true", tag.Groups[4].Value));
                continue;
            }

            string trimmed = line.TrimStart();
            // Doc lines and standalone attributes sit between a tag and what it is on.
            if (trimmed.StartsWith("///", StringComparison.Ordinal) || (trimmed.StartsWith('[') && !trimmed.Contains("public ", StringComparison.Ordinal)))
                continue;

            Match declared = Struct().Match(line);
            if (declared.Success && ShapeInterface().IsMatch(declared.Groups[2].Value))
                _shapes.Add(declared.Groups[1].Value);
            string? name = declared.Success ? declared.Groups[1].Value : Method().Match(line) is { Success: true } method ? method.Groups[1].Value : null;
            if (name is not null && pending.Count > 0)
            {
                if (!_tags.TryGetValue(name, out List<HandleTag>? list))
                    _tags[name] = list = [];
                list.AddRange(pending);
            }

            pending.Clear();
        }
    }
}
