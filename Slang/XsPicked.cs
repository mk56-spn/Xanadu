using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// Systems the GPU picks (<c>system warm launched by next each …</c>): every system launched by one <c>block Commands</c>
/// is one picked step, at the first one's place in the order, each its place among them as written (0 the first): the
/// number a pick writes with <c>next.set(k, pass, groups)</c>.
/// </summary>
internal static class XsPicked
{
    /// <summary>
    /// The steps of <paramref name="ordered"/>: <paramref name="step"/>'s for the rest, and for those launched by a block
    /// one picked step each block, its commands list still to be found (<see cref="Bind"/>).
    /// </summary>
    public static IEnumerable<BuildStep> Steps(IReadOnlyList<SystemItem> ordered, IReadOnlyList<SystemItem> written, Func<SystemItem, BuildStep> step,
        Func<SystemItem, int> pass, Dictionary<BuildPicked, string> blocks)
    {
        HashSet<string> placed = [];
        foreach (SystemItem system in ordered)
        {
            if (system.LaunchedBy is not { } commands)
            {
                yield return step(system);
                continue;
            }

            if (!placed.Add(commands))
                continue;
            int[] passes = [.. written.Where(other => other.LaunchedBy == commands).Select(pass)];
            if (passes.Length > BuildPicked.MostPasses)
                throw new XsError("", system.Line, $"{commands} launches {passes.Length} systems; a set picks between at most {BuildPicked.MostPasses}");
            var picked = new BuildPicked(step(system).Index, -1, passes);
            blocks[picked] = commands;
            yield return picked;
        }
    }

    /// <summary>Each picked step's commands: the list its block laid (<c>next_words</c>).</summary>
    public static List<BuildStep> Bind(List<BuildStep> steps, Dictionary<BuildPicked, string> blocks, List<BuildBuffer> buffers) =>
        [.. steps.Select(step => step is BuildPicked picked && blocks.TryGetValue(picked, out string? block)
            ? picked with { Commands = buffers.FindIndex(buffer => buffer.Bundle == block && buffer.Name == $"{block}_words") }
            : step)];
}
