using System;
using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>
/// A front end's call of a library pass or schedule on a declared block (<c>world.flush</c> on the stack's <c>world</c>,
/// <c>motif.rebuild(make)</c> lending the stack's pass <c>make</c>): what XSlang hands the plan where the old path writes
/// <c>world.flush();</c> into <c>graph()</c>. The plan turns it into a <see cref="BuildCall"/> of the library's pass as
/// lent that block, or the schedule inlined (<see cref="Resolved"/>); a made plan never holds one.
/// </summary>
/// <param name="Passes">The stack's passes lent to a schedule's pass parameters, in order.</param>
internal sealed record BuildBlockCall(int Index, string Block, string Verb, BuildExpression[]? Numbers = null, int[]? Passes = null) : BuildStep(Index)
{
    /// <summary>
    /// <paramref name="steps"/> with every block call a call of its library pass, lent passes added to <paramref name="passes"/>,
    /// or its library schedule read by <paramref name="inline"/>.
    /// </summary>
    public static List<BuildStep> Resolved(List<BuildStep> steps, IReadOnlyList<BuildBundle> bundles, List<BuildPass> passes, IReadOnlyList<BuildBuffer> buffers,
        Func<StackLibrary, LibrarySchedule, BuildLending, string, int, BuildInline> inline)
    {
        BuildStep One(BuildStep step) => step switch
        {
            BuildBlockCall call => call.Resolve(bundles, passes, buffers, inline),
            BuildBranch branch => branch with { Yes = [.. branch.Yes.Select(One)], No = [.. branch.No.Select(One)] },
            BuildLoop loop => loop with { Body = [.. loop.Body.Select(One)] },
            _ => step,
        };
        return [.. steps.Select(One)];
    }

    private BuildStep Resolve(IReadOnlyList<BuildBundle> bundles, List<BuildPass> passes, IReadOnlyList<BuildBuffer> buffers,
        Func<StackLibrary, LibrarySchedule, BuildLending, string, int, BuildInline> inline)
    {
        BuildBundle block = bundles.FirstOrDefault(bundle => bundle.Name == Block)
            ?? throw new BuildProblem(Index, $"{Block}.{Verb} calls on {Block}, which the stack doesn't declare.");
        BuildExpression[] numbers = Numbers ?? [];
        int[] lent = Passes ?? [];
        if (StackLibrary.On(block.Block.Name, Verb) is [(var scheduled, null, { } schedule)])
        {
            BuildParameter[] rest = [.. schedule.Parameters.Skip(1)];
            if (schedule.Parameters[0].Block is null || rest.Any(parameter => parameter.IsBuffer || parameter.Block is not null)
                || rest.Count(parameter => parameter.IsNumber) != numbers.Length || rest.Count(parameter => parameter.Pass) != lent.Length)
                throw new BuildProblem(Index, $"{Block}.{Verb} takes {string.Join(", ", rest.Select(parameter => parameter.Pass ? $"a system ({parameter.Name})" : parameter.Name))}; "
                    + $"given {numbers.Length} number{(numbers.Length == 1 ? "" : "s")} and {lent.Length} system{(lent.Length == 1 ? "" : "s")}.");
            return inline(scheduled, schedule, new BuildLending(numbers, [], [block], lent), $"{Block}.{Verb}", Index);
        }

        if (StackLibrary.On(block.Block.Name, Verb) is not [(var library, { } declared, null)])
            throw new BuildProblem(Index, BuildCallChecks.NoPass(block, Verb));
        int wanted = declared.Parameters.Count(parameter => parameter.IsNumber);
        if (declared.Parameters.Count(parameter => parameter.Block is null) != wanted || numbers.Length != wanted || lent.Length > 0)
            throw new BuildProblem(Index, $"{Block}.{Verb} takes {Block} and {wanted} number{(wanted == 1 ? "" : "s")}; given {numbers.Length}.");
        return new BuildCall(Index, Lent(declared, library, new BuildLending(numbers, [], [block], []), Index, passes, buffers), numbers);
    }

    /// <summary>The library pass as lent these buffers and blocks: one pass for each distinct lending, made on first use.</summary>
    public static int Lent(BuildPass declared, StackLibrary library, BuildLending lending, int site, List<BuildPass> passes, IReadOnlyList<BuildBuffer> buffers)
    {
        int at = passes.FindIndex(pass => pass.Library == library && pass.Name == declared.Name && pass.Bound.SequenceEqual(lending.Buffers)
            && pass.Blocks.SequenceEqual(lending.Blocks));
        if (at >= 0)
            return at;
        passes.Add(BuildArguments.OverLent(declared with { Library = library, Bound = lending.Buffers, Blocks = lending.Blocks, Start = site, End = site }, lending, buffers));
        return passes.Count - 1;
    }
}
