using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>What a call hands its pass or schedule: numbers as expressions, and the buffers, blocks and passes it lends, in order.</summary>
internal sealed record BuildLending(BuildExpression[] Numbers, int[] Buffers, BuildBundle[] Blocks, int[] Passes);

/// <summary>
/// The names a call can lend where it is written: the stack's own (in <c>graph()</c>) or what a library schedule was lent.
/// Each lookup gives -1 or null for a name not in sight.
/// </summary>
internal sealed record CallSight(IReadOnlyList<BuildBuffer> Buffers, System.Func<string, int> Buffer, System.Func<string, BuildBundle?> Block,
    System.Func<string, int> Pass, bool InSchedule);

/// <summary>Reads a call's arguments against the parameters it calls, as <see cref="BuildLending"/>.</summary>
internal static class BuildArguments
{
    public static BuildLending Read(BuildTokens tokens, CallSight sight, string called, BuildParameter[] parameters, int index)
    {
        tokens.Expect("(");
        var numbers = new List<BuildExpression>();
        var buffers = new List<int>();
        var blocks = new List<BuildBundle>();
        var passes = new List<int>();
        string where = sight.InSchedule ? "the schedule was lent" : "the stack declares";
        for (int k = 0; !tokens.Is(")"); k++)
        {
            if (k > 0)
                tokens.Expect(",");
            if (k >= parameters.Length)
                throw new BuildProblem(index, BuildCallChecks.Takes(called, parameters));
            BuildParameter parameter = parameters[k];
            if (parameter.IsNumber)
            {
                numbers.Add(tokens.Expression());
                continue;
            }

            BuildToken given = tokens.Peek;
            string name = tokens.ExpectName();
            if (parameter.Pass)
            {
                int pass = sight.Pass(name);
                passes.Add(pass >= 0 ? pass
                    : throw new BuildProblem(given.Index, $"{called} takes a pass for {parameter.Name}; {name} isn't a [Pass] {(sight.InSchedule ? "the schedule was lent" : "of the stack's")}."));
                continue;
            }

            if (parameter.Block is not null)
            {
                BuildBundle block = sight.Block(name)
                    ?? throw new BuildProblem(given.Index, $"{called} takes a {parameter.Block} for {parameter.Name}; {name} isn't a block {where}.");
                BuildCallChecks.Block(block, parameter, called, given.Index);
                blocks.Add(block);
                continue;
            }

            int buffer = sight.Buffer(name);
            if (buffer < 0)
                throw new BuildProblem(given.Index, $"{called} takes a buffer for {parameter.Name}; {name} isn't one {where}.");
            if (BuildCallChecks.Element(sight.Buffers[buffer].Type) != BuildCallChecks.Element(parameter.BufferType!))
                throw new BuildProblem(given.Index,
                    $"{called} takes List<{parameter.BufferType}> for {parameter.Name}; {sight.Buffers[buffer].Name} holds {sight.Buffers[buffer].Type}.");
            buffers.Add(buffer);
        }

        tokens.Expect(")");
        tokens.Expect(";");
        if (numbers.Count + buffers.Count + blocks.Count + passes.Count != parameters.Length)
            throw new BuildProblem(index, BuildCallChecks.Takes(called, parameters));
        return new BuildLending([.. numbers], [.. buffers], [.. blocks], [.. passes]);
    }

    /// <summary>
    /// <paramref name="pass"/> as lent: when it runs over a block it takes (<c>over: w</c>), a thread for each that
    /// block's <c>[Copies]</c> part counts, sized on the GPU.
    /// </summary>
    public static BuildPass OverLent(BuildPass pass, BuildLending lending, IReadOnlyList<BuildBuffer> buffers)
    {
        string[] blocks = [.. pass.Parameters.Where(parameter => parameter.Block is not null).Select(parameter => parameter.Name)];
        if (pass.OverName is not { } over || System.Array.IndexOf(blocks, over) is not (>= 0 and var k))
            return pass;
        return lending.Blocks[k].CountIn is { } count
            ? pass with { Over = null, OverBuffer = buffers.ToList().FindIndex(buffer => buffer.Name == count) }
            : throw new BuildProblem(pass.Start, $"{pass.Name} runs over {over}, a {lending.Blocks[k].Type}, which has no count to size by.");
    }
}
