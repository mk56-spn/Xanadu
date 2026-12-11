using System.Collections.Generic;

namespace Xanadu.Slang;

/// <summary>
/// XSlang's own words (Docs/xslang/grammar.md) for the one text guesser that remains, the colour conversions'
/// (<see cref="SlangColourConversions"/>): which can stand before a name without declaring it. Which words are keywords
/// where is the analysis's (its parser tags them, XSlang/Analysis).
/// </summary>
public static class XsWords
{
    /// <summary>Keywords wherever they stand in an .xs file: no body names a thing so.</summary>
    private static readonly HashSet<string> Always =
    [
        "list", "image", "resource", "inbox", "outbox", "texture", "component", "tag", "query", "block", "fixture",
        "system", "after", "once", "each", "in", "out", "from", "repeat", "when", "launch", "launched", "raster", "merge",
        "into", "spawn", "despawn", "given", "with", "without", "of", "as",
    ];

    /// <summary>
    /// Words after which a name is used, not declared (<c>merge look(…) into frame;</c>, <c>despawn e;</c>,
    /// <c>add s to e;</c>).
    /// </summary>
    public static readonly IReadOnlySet<string> BeforeAName = new HashSet<string>(Always)
    {
        "add", "remove", "to", "from", "max", "row", "entity", "pixel", "fragment", "meshlet", "cell", "count", "counts", "parts",
        "by", "groups", "is", "blend", "grid", "quad", "item", "corners", "triangles", "triangle",
    };
}
