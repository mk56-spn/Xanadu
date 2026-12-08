using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// The steps of a stack's systems in their order. Systems the GPU picks (<c>system warm launched by next each …</c>):
/// every system launched by one <c>block Commands</c> is one picked step, at the first one's place, each its place among
/// them as written (0 the first): the number a pick writes with <c>next.set(k, pass, groups)</c>. Systems that repeat over
/// the same round (<c>repeat jump &lt; FULL</c>, the same name and count) and run one after another are one loop.
/// </summary>
internal static class XsSteps
{
    /// <summary>
    /// The steps of <paramref name="ordered"/>: <paramref name="step"/>'s, a round's systems in one loop, and for those
    /// launched by a block one picked step each block, its commands list still to be found (<see cref="Bind"/>).
    /// </summary>
    public static List<BuildStep> Of(IReadOnlyList<SystemItem> ordered, IReadOnlyList<SystemItem> written, Func<SystemItem, BuildStep> step,
        Func<SystemItem, int> pass, Dictionary<BuildPicked, string> blocks)
    {
        List<BuildStep> steps = [];
        HashSet<string> placed = [];
        HashSet<Repeat> rounds = [];
        Repeat? last = null;
        foreach (SystemItem system in ordered)
        {
            Repeat? round = system.Repeat;
            if (system.LaunchedBy is { } commands)
            {
                last = null;
                if (!placed.Add(commands))
                    continue;
                int[] passes = [.. written.Where(other => other.LaunchedBy == commands).Select(pass)];
                if (passes.Length > BuildPicked.MostPasses)
                    throw new XsError("", system.Line, $"{commands} launches {passes.Length} systems; a set picks between at most {BuildPicked.MostPasses}");
                var picked = new BuildPicked(step(system).Index, -1, passes);
                blocks[picked] = commands;
                steps.Add(picked);
                continue;
            }

            BuildStep made = step(system);
            if (round is not null && round == last && steps[^1] is BuildLoop loop && made is BuildLoop own)
            {
                steps[^1] = loop with { Body = [.. loop.Body, .. own.Body] };
                continue;
            }

            if (round is not null && made is BuildLoop && !rounds.Add(round))
                throw new XsError("", system.Line, $"{system.Name} repeats over {round.Round} < {round.Count} with systems that don't run just before it: put it after them");
            last = made is BuildLoop ? round : null;
            steps.Add(made);
        }

        return steps;
    }

    /// <summary>Each picked step's commands: the list its block laid (<c>next_words</c>).</summary>
    public static List<BuildStep> Bind(List<BuildStep> steps, Dictionary<BuildPicked, string> blocks, List<BuildBuffer> buffers) =>
        [.. steps.Select(step => step is BuildPicked picked && blocks.TryGetValue(picked, out string? block)
            ? picked with { Commands = buffers.FindIndex(buffer => buffer.Bundle == block && buffer.Name == $"{block}_words") }
            : step)];

    /// <summary>
    /// A block's library pass or schedule run at the top level (<c>field.spread(fade, spread);</c>, <c>motif.rebuild(make);</c>,
    /// <c>ui.run(view);</c>) as a system for ordering. A read-only schedule or draw reads its receiver block rather than writing it;
    /// any other declared arguments are recorded as reads so writers run first.
    /// </summary>
    public static SystemItem BlockRun(UseItem use, IReadOnlyList<SystemItem> lent, IReadOnlyDictionary<string, string> blockTypes,
        IReadOnlySet<string> declared)
    {
        (string block, string verb) = use.OnBlock!.Value;
        bool readOnly = blockTypes.TryGetValue(block, out string? type)
            && StackLibrary.On(type, verb) is [(_, var pass, var schedule)]
            && (pass?.Draw is not null || schedule?.ReadOnly == true);
        IEnumerable<string> argReads = use.Arguments.Select(a => a.Trim()).Where(declared.Contains);
        string[] reads = [.. (readOnly ? argReads.Prepend(block) : argReads).Concat(lent.SelectMany(system => system.Reads)).Distinct()];
        string[] writes = readOnly
            ? [.. lent.SelectMany(system => system.Own is { } own ? system.Writes.Append(own) : system.Writes).Distinct()]
            : [block, .. lent.SelectMany(system => system.Own is { } own ? system.Writes.Append(own) : system.Writes).Where(name => name != block).Distinct()];
        return new(use.At, use.Line, $"{block}_{verb}", null,
            [.. (use.After ?? []).Concat(lent.SelectMany(system => system.After)).Distinct()], new OnceDomain(), reads, writes,
            new Span(use.At.End, use.At.End), [], When: use.When);
    }

    /// <summary>Its step: a call of the library's pass or schedule, resolved once all bundles, buffers and images exist.</summary>
    public static BuildStep BlockStep(UseItem use, int at, IReadOnlyDictionary<string, int> lent) =>
        XsCompute.When(new BuildBlockCall(at, use.OnBlock!.Value.Block, use.OnBlock.Value.Verb, [.. use.Arguments], lent), use.When, at);
}
