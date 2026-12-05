using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// XSlang's own words (Docs/xslang/grammar.md) as the editor sees them: which are keywords where, and which can stand
/// before a name without declaring it. Some are also ordinary names in a body (<c>max</c>, <c>count</c>, <c>row</c>,
/// <c>frame</c>, <c>to</c>), so they are keywords only in the place the grammar puts them.
/// </summary>
public static partial class XsWords
{
    /// <summary>Keywords wherever they stand in an .xs file: no body names a thing so.</summary>
    private static readonly HashSet<string> Always =
    [
        "list", "image", "resource", "inbox", "outbox", "texture", "component", "tag", "query", "block", "fixture",
        "system", "after", "once", "each", "reads", "writes", "repeat", "when", "launch", "launched", "raster", "merge",
        "into", "spawn", "despawn", "given", "with", "without", "of", "as",
    ];

    /// <summary>
    /// Words after which a name is used, not declared (<c>merge look(…) into frame;</c>, <c>despawn e;</c>,
    /// <c>add s to e;</c>): the name guessers (<see cref="SlangNames"/>, <see cref="SlangUnused"/>) skip them.
    /// </summary>
    public static readonly IReadOnlySet<string> BeforeAName = new HashSet<string>(Always)
    {
        "add", "remove", "to", "from", "max", "row", "entity", "pixel", "fragment", "meshlet", "cell", "count", "counts",
        "by", "groups", "is", "blend", "grid", "corners", "triangles", "triangle",
    };

    /// <summary>The kind <paramref name="word"/> takes in an .xs line, or null where it is an ordinary name.</summary>
    /// <param name="before">The name just before it on the line (numbers and signs skipped), or null at its start.</param>
    /// <param name="after">The name just after it on the line, or null.</param>
    /// <param name="next">The first character after it that isn't a space, or '\0'.</param>
    /// <param name="first">The line's first name.</param>
    /// <param name="onLine">Whether the line holds a word.</param>
    internal static TokenKind? Kind(string word, string? before, string? after, char next, string? first, Func<string, bool> onLine)
    {
        if (before == "system")
            return TokenKind.Function;
        if (Always.Contains(word))
            return TokenKind.Keyword;
        bool call = next == '(';
        bool named = next is '.' or '[' or '=';
        bool keyword = word switch
        {
            "row" or "pixel" or "fragment" or "meshlet" => before == "each",
            "entity" => before == "each" || first == "query",
            "max" => !call && (onLine("each") || first == "query"),
            "by" => before is "given" or "launched",
            "host" => before == "by",
            "groups" => after == "of",
            "grid" => before is "raster" or "launch",
            "cell" => before == "grid",
            "count" or "counts" => !call && !named && onLine("launch"),
            "corners" or "triangles" or "triangle" => !call && !named && (onLine("raster") || onLine("meshlet")),
            "add" or "remove" => !call && before is null,
            "to" => first == "add",
            "from" => first == "remove",
            "is" => after == "none",
            "none" => before == "is",
            "blend" => before == "with",
            "frame" => before == "into",
            "strip" => before == "as",
            _ => false,
        };
        return keyword ? TokenKind.Keyword : null;
    }

    /// <summary>The names on a line, before any // comment: where each starts and ends.</summary>
    internal static List<(int Start, int End)> Names(string line)
    {
        int comment = line.IndexOf("//", StringComparison.Ordinal);
        string code = comment < 0 ? line : line[..comment];
        var names = new List<(int, int)>();
        foreach (Match match in Name().Matches(code))
            names.Add((match.Index, match.Index + match.Length));
        return names;
    }

    [GeneratedRegex(@"(?<![\w.""])[A-Za-z_]\w*")]
    private static partial Regex Name();
}
