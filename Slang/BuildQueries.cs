using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Xanadu.Slang;

/// <summary>
/// A stack's queries over the world (xanadu.world, <c>query name = entity with T;</c>): a list of the live entities
/// holding every kind it names, filled again at each group's end, once the world's flush has run.
/// </summary>
/// <remarks>
/// A group's end is the world's flush (shared: the host runs it once for every stack), then each stack's own
/// <c>queriesCleared</c> and <c>queriesGathered</c> over the world's rows.
/// </remarks>
public static class BuildQueries
{
    /// <summary>The flush's passes, in order: how the host finds a group's end in a stack's nodes.</summary>
    public static readonly string[] FlushPasses = ["world.flush", "world.counted", "world.laid", "world.carried", "world.flushed"];

    /// <summary>The pass that clears every query.</summary>
    public const string Cleared = "queriesCleared";

    /// <summary>The pass that lists every query's entities again, over the world's rows.</summary>
    public const string Gathered = "queriesGathered";

    /// <summary>
    /// The two functions that fill a stack's queries, plain Slang: <see cref="Cleared"/> (one thread) empties them,
    /// <see cref="Gathered"/> (a thread a world row) adds each row's entity to every query whose kinds its archetype holds.
    /// </summary>
    internal static (string Cleared, string Gathered) Fills(IReadOnlyList<(string Name, string[] Holds, string[] Lacks)> queries)
    {
        var cleared = new StringBuilder($"void {Cleared}(uint i)\n{{\n");
        foreach ((string name, _, _) in queries)
            cleared.Append($"    {name}.clear();\n");
        var gathered = new StringBuilder($"void {Gathered}(uint k)\n{{\n    uint2 row = world.row(k);\n    Entity entity = world.at(row.x);\n");
        foreach ((string name, string[] holds, string[] lacks) in queries)
            gathered.Append($"    if ({Matches("row.y", holds, lacks)}) {name}.add(entity);\n");
        return ($"{cleared}}}\n\n", $"{gathered}}}\n\n");
    }

    /// <summary>The test that archetype <paramref name="archetype"/> holds every kind of <paramref name="holds"/> and none of <paramref name="lacks"/>.</summary>
    internal static string Matches(string archetype, IEnumerable<string> holds, IEnumerable<string> lacks) =>
        string.Join(" && ", holds.Select(kind => $"world.holds({archetype}, {kind}.id())")
            .Concat(lacks.Select(kind => $"!world.holds({archetype}, {kind}.id())")));
}
