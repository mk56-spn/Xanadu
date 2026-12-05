using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>
/// A front end's call of a library pass on a declared block, taking nothing else (<c>world.flush</c> on the stack's
/// <c>world</c>): what XSlang hands the plan where the old path writes <c>world.flush();</c> into <c>graph()</c>. The
/// plan turns it into a <see cref="BuildCall"/> of the library's pass as lent that block (<see cref="Resolved"/>); a made
/// plan never holds one.
/// </summary>
internal sealed record BuildBlockCall(int Index, string Block, string Verb) : BuildStep(Index)
{
    /// <summary><paramref name="steps"/> with every block call a call of its library pass, lent passes added to <paramref name="passes"/>.</summary>
    public static List<BuildStep> Resolved(List<BuildStep> steps, IReadOnlyList<BuildBundle> bundles, List<BuildPass> passes, IReadOnlyList<BuildBuffer> buffers) =>
        [.. steps.Select(step => step is BuildBlockCall call ? call.Resolve(bundles, passes, buffers) : step)];

    private BuildCall Resolve(IReadOnlyList<BuildBundle> bundles, List<BuildPass> passes, IReadOnlyList<BuildBuffer> buffers)
    {
        BuildBundle block = bundles.FirstOrDefault(bundle => bundle.Name == Block)
            ?? throw new BuildProblem(Index, $"{Block}.{Verb} calls on {Block}, which the stack doesn't declare.");
        if (StackLibrary.On(block.Block.Name, Verb) is not [(var library, { } declared, null)])
            throw new BuildProblem(Index, BuildCallChecks.NoPass(block, Verb));
        if (declared.Parameters.Count(parameter => parameter.Block is null) > 0)
            throw new BuildProblem(Index, $"{Block}.{Verb} takes more than {Block}; a block call from XSlang lends the block alone.");
        return new BuildCall(Index, Lent(declared, library, new BuildLending([], [], [block], []), Index, passes, buffers), []);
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
