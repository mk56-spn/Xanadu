namespace Xanadu.Slang;

/// <summary>One step of a <c>build()</c> schedule.</summary>
public abstract record BuildStep(int Index);

/// <summary>A pass run: <c>hist(round);</c>.</summary>
public sealed record BuildCall(int Index, int Pass, BuildExpression[] Arguments) : BuildStep(Index);

/// <summary>
/// A draw run into images by their places in <see cref="StackBuild.Images"/>, one for each output in order:
/// <c>vase(colour);</c>, <c>vase(depth, normals, bases);</c>; or onto the frame, <c>vase(frame);</c> (<see cref="Frame"/>).
/// <paramref name="Depth"/> is an optional <c>[Depth]</c> hardware depth image target (-1 for the pooled depth).
/// </summary>
public sealed record BuildDraw(int Index, int Pass, int[] Targets, int Depth = -1, BuildExpression[]? Arguments = null) : BuildStep(Index)
{
    /// <summary>The target that is the frame: the draw is an exit.</summary>
    public const int Frame = -2;

    public bool Exits => Targets is [Frame];

    public BuildExpression[] Args => Arguments ?? [];
}

/// <summary><c>present(colour, depth);</c>: the images the item shows this frame, by their places in <see cref="StackBuild.Images"/> (depth -1 for none).</summary>
public sealed record BuildPresent(int Index, int Colour, int Depth) : BuildStep(Index);

/// <summary><c>for (uint v = start; test; update) body</c>; <paramref name="Op"/> is <c>++</c>, <c>--</c> or an assignment like <c>+=</c>.</summary>
public sealed record BuildLoop(int Index, string Variable, BuildExpression Start, BuildExpression Test, string Op, BuildExpression? By,
    BuildStep[] Body) : BuildStep(Index);

/// <summary><c>if (test) yes else no</c>.</summary>
public sealed record BuildBranch(int Index, BuildExpression Test, BuildStep[] Yes, BuildStep[] No) : BuildStep(Index);

/// <summary><c>uint n = value;</c>: a name the steps after it read.</summary>
public sealed record BuildLet(int Index, string Variable, BuildExpression Value) : BuildStep(Index);

/// <summary>
/// A library's schedule called: <c>bvh.sort(n, keys, ids, …)</c>. Its body runs with only its
/// uint parameters (<paramref name="Parameters"/>, given <paramref name="Arguments"/>) and the
/// library's constants in sight; the buffers the call lent are already bound in its steps.
/// </summary>
public sealed record BuildInline(int Index, StackLibrary Library, string Name, string[] Parameters, BuildExpression[] Arguments,
    BuildStep[] Body) : BuildStep(Index);

/// <summary>A problem in a BUILD brick at a place in the body (a character index), worded for the author.</summary>
public sealed class BuildProblem(int index, string message) : Exception(message)
{
    public int Index { get; } = index;
}
