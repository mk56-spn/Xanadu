using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// A stack's queries over the world (xanadu.world): <c>[With(T)] [Without(T)] Query&lt;A, B&gt; name;</c> is a list of the
/// live entities holding every component it names and the tags it asks for, filled again at each group's end, once the
/// world's flush has run. A draw runs over it as over any list, <c>copies: name</c>, and reads each copy's entity,
/// <c>world.get&lt;A&gt;(name[copy])</c>. Each system over entities runs over a query too, one of its own or one it
/// shares with a system or declared query asking the same.
/// </summary>
/// <remarks>
/// In a stack with groups the queries are filled in the pass that lists the world's live places after the flush
/// (<c>queriesCleared</c> settles the flush and clears them, <c>queriesGathered</c> lists each place), so a group's end is
/// three passes whatever it holds. A stack with queries and no groups fills them first thing in <c>graph()</c>, from the
/// world's live list.
/// </remarks>
public static partial class BuildQueries
{
    /// <summary>What fills the stack's queries again.</summary>
    public const string Refresh = "queriesCleared(); queriesGathered(); ";

    /// <summary>A group's end: the world's flush, and the live places and the queries listed again.</summary>
    public static string GroupEnd(bool queried) => queried ? "world.flush(); " + Refresh : "world.flush(); world.flushed(); world.gathered(); ";

    [GeneratedRegex(@"(?<attrs>(?:\[\s*(?:With|Without|Size)\s*\([^)]*\)\s*\]\s*)*)\bQuery\s*<(?<types>[^>]*)>\s+(?<name>\w+)\s*;")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"\[\s*(?<kind>With|Without|Size)\s*\((?<args>[^)]*)\)\s*\]")]
    private static partial Regex Attribute();

    private sealed record Query(string Name, string Size, string[] Holds, string[] Lacks)
    {
        public string Key => $"{string.Join(",", Holds.Order())}!{string.Join(",", Lacks.Order())}";
    }

    /// <summary>Whether <paramref name="code"/> (comments blanked) declares a query.</summary>
    public static bool Declares(string code) => Declaration().IsMatch(code);

    /// <summary>
    /// <paramref name="text"/> with each query a <c>Gathered&lt;Entity&gt;</c> list in its place, and in
    /// <paramref name="made"/> the lists of <paramref name="systems"/> and the two passes that fill them all. Each system's
    /// list is in <paramref name="lists"/>, by name. <paramref name="grouped"/>: the stack runs groups, so the passes
    /// settle the world's flush and list its places too.
    /// </summary>
    internal static string Lower(string text, string[] components, string[] tags, string owner, IEnumerable<WorldSystem> systems,
        bool grouped, out string made, out Dictionary<string, string> lists)
    {
        made = "";
        lists = [];
        List<Match> declared = [.. Declaration().Matches(BuildText.Blank(text)).Cast<Match>()];
        var queries = new List<Query>();
        var lowered = new StringBuilder(text);
        foreach (Match match in Enumerable.Reverse(declared))
        {
            Query query = Read(match, components, tags);
            queries.Insert(0, query);
            lowered.Remove(match.Index, match.Length).Insert(match.Index, $"[Size({query.Size})] Gathered<Entity> {query.Name};");
        }

        var own = new StringBuilder();
        string whole = BuildWorld.Size.ToString();
        foreach (WorldSystem system in systems)
        {
            var asks = new Query(system.Name + "Query", whole, system.Holds, system.Without);
            if (queries.Find(query => query.Key == asks.Key && query.Size == whole) is { } same)
                asks = same;
            else
            {
                queries.Add(asks);
                own.Append($"[Size({whole})] Gathered<Entity> {asks.Name};\n");
            }

            lists[system.Name] = asks.Name;
        }

        if (queries.Count == 0)
            return text;
        var cleared = new StringBuilder("[Pass(1, over: 1)]\nvoid queriesCleared(uint i)\n{\n");
        if (grouped)
            cleared.Append("    world.settled();\n");
        foreach (Query query in queries)
            cleared.Append($"    {query.Name}.clear();\n");
        var gathered = new StringBuilder(grouped
            ? $"[Pass(over: {whole})]\nvoid queriesGathered(uint index)\n{{\n    world.gather(index);\n    Entity entity = world.at(index);\n    if ((entity.generation & 1u) == 0) return;\n"
            : "[Pass(over: world)]\nvoid queriesGathered(uint k)\n{\n    uint index = world.living(k);\n    Entity entity = world.at(index);\n");
        foreach (Query query in queries)
        {
            IEnumerable<string> tests = query.Holds.Select(type => $"{BuildWorld.Stamps(type, owner)}[index] == entity.generation")
                .Concat(query.Lacks.Select(type => $"{BuildWorld.Stamps(type, owner)}[index] != entity.generation"));
            gathered.Append($"    if ({string.Join(" && ", tests)}) {query.Name}.add(entity);\n");
        }

        made = $"{own}{cleared}}}\n\n{gathered}}}\n\n";
        return lowered.ToString();
    }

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
