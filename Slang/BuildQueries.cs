using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// A stack's queries over the world (xanadu.world): <c>[With(T)] [Without(T)] Query&lt;A, B&gt; name;</c> is a list of the
/// live entities holding every component it names and the tags it asks for, filled again at each group's end, once the
/// world's flush has run. A draw runs over it as over any list, <c>copies: name</c>, and reads each copy's entity,
/// <c>world.get&lt;A&gt;(name[copy])</c>. Systems need none: they run over the world's rows.
/// </summary>
/// <remarks>
/// A group's end is the world's flush (shared: the host runs it once for every stack), then each stack's own
/// <c>queriesCleared</c> and <c>queriesGathered</c> over the world's rows. A stack with queries and no groups fills
/// them first thing in <c>graph()</c>.
/// </remarks>
public static partial class BuildQueries
{
    /// <summary>What fills the stack's queries again.</summary>
    public const string Refresh = "queriesCleared(); queriesGathered(); ";

    /// <summary>The world's flush, the same in every stack: the host runs it once a group for all of them.</summary>
    public const string Flush = "world.flush(); world.counted(); world.laid(); world.carried(); world.flushed(); ";

    /// <summary>The flush's passes, in order: how the host finds a group's end in a stack's nodes.</summary>
    public static readonly string[] FlushPasses = ["world.flush", "world.counted", "world.laid", "world.carried", "world.flushed"];

    /// <summary>A group's end: the world's flush, then this stack's queries listed again.</summary>
    public static string GroupEnd(bool queried) => queried ? Flush + Refresh : Flush;

    [GeneratedRegex(@"(?<attrs>(?:\[\s*(?:With|Without|Size)\s*\([^)]*\)\s*\]\s*)*)\bQuery\s*<(?<types>[^>]*)>\s+(?<name>\w+)\s*;")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"\[\s*(?<kind>With|Without|Size)\s*\((?<args>[^)]*)\)\s*\]")]
    private static partial Regex Attribute();

    private sealed record Query(string Name, string Size, string[] Holds, string[] Lacks);

    /// <summary>Whether <paramref name="code"/> (comments blanked) declares a query.</summary>
    public static bool Declares(string code) => Declaration().IsMatch(code);

    /// <summary>
    /// <paramref name="text"/> with each query a <c>Gathered&lt;Entity&gt;</c> list in its place, and in
    /// <paramref name="made"/> the two passes that fill them all, over the world's rows.
    /// </summary>
    internal static string Lower(string text, string[] components, string[] tags, out string made)
    {
        made = "";
        List<Match> declared = [.. Declaration().Matches(BuildText.Blank(text)).Cast<Match>()];
        if (declared.Count == 0)
            return text;
        var queries = new List<Query>();
        var lowered = new StringBuilder(text);
        foreach (Match match in Enumerable.Reverse(declared))
        {
            Query query = Read(match, components, tags);
            queries.Insert(0, query);
            lowered.Remove(match.Index, match.Length).Insert(match.Index, $"[Size({query.Size})] Gathered<Entity> {query.Name};");
        }

        var cleared = new StringBuilder("[Pass(1, over: 1)]\nvoid queriesCleared(uint i)\n{\n");
        foreach (Query query in queries)
            cleared.Append($"    {query.Name}.clear();\n");
        var gathered = new StringBuilder("[Pass(over: world)]\nvoid queriesGathered(uint k)\n{\n    uint2 row = world.row(k);\n    Entity entity = world.at(row.x);\n");
        foreach (Query query in queries)
            gathered.Append($"    if ({Matches("row.y", query.Holds, query.Lacks)}) {query.Name}.add(entity);\n");
        made = $"{cleared}}}\n\n{gathered}}}\n\n";
        return lowered.ToString();
    }

    /// <summary>The test that archetype <paramref name="archetype"/> holds every kind of <paramref name="holds"/> and none of <paramref name="lacks"/>.</summary>
    internal static string Matches(string archetype, IEnumerable<string> holds, IEnumerable<string> lacks) =>
        string.Join(" && ", holds.Select(kind => $"world.holds({archetype}, {kind}.id())")
            .Concat(lacks.Select(kind => $"!world.holds({archetype}, {kind}.id())")));

    private static Query Read(Match match, string[] components, string[] tags)
    {
        string name = match.Groups["name"].Value, size = BuildWorld.Size.ToString();
        string[] holds = [.. match.Groups["types"].Value.Split(',').Select(type => type.Trim()).Where(type => type.Length > 0)];
        foreach (string type in holds.Where(type => !components.Contains(type)))
            throw new BuildProblem(match.Index, $"{name} asks for {type}, which is no component: mark it [Component] struct {type} {{ … }};.");
        List<string> with = [], without = [];
        foreach (Match attribute in Attribute().Matches(match.Groups["attrs"].Value))
        {
            string[] args = [.. attribute.Groups["args"].Value.Split(',').Select(arg => arg.Trim()).Where(arg => arg.Length > 0)];
            switch (attribute.Groups["kind"].Value)
            {
                case "Size":
                    size = attribute.Groups["args"].Value.Trim();
                    break;
                case "With":
                    with.AddRange(args);
                    break;
                default:
                    without.AddRange(args);
                    break;
            }
        }

        foreach (string type in with.Concat(without).Where(type => !components.Contains(type) && !tags.Contains(type)))
            throw new BuildProblem(match.Index, $"{name} filters on {type}, which is no component or tag: mark it [Tag] struct {type} {{}};.");
        if (holds.Length == 0 && with.Count == 0)
            throw new BuildProblem(match.Index, $"{name} names no component or tag, so it would list every entity: take one, Query<T>, or [With(T)].");
        return new Query(name, size, [.. holds.Concat(with).Distinct()], [.. without]);
    }
}
