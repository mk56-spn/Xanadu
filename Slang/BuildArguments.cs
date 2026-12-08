using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>What a call hands its pass or schedule: numbers as expressions, and the buffers, blocks, passes and images it lends, in order.</summary>
internal sealed record BuildLending(BuildExpression[] Numbers, int[] Buffers, BuildBundle[] Blocks, int[] Passes, int[]? BoundImages = null)
{
    public int[] Images { get; } = BoundImages ?? [];
}

/// <summary>
/// The names a call can lend where it is written: the stack's own (in <c>graph()</c>) or what a library schedule was lent.
/// Each lookup gives -1 or null for a name not in sight.
/// </summary>
internal sealed record CallSight(IReadOnlyList<BuildBuffer> Buffers, System.Func<string, int> Buffer, System.Func<string, BuildBundle?> Block,
    System.Func<string, int> Pass, bool InSchedule, IReadOnlyList<BuildImage> AllImages, System.Func<string, string?, int> Image);

/// <summary>Reads a call's arguments against the parameters it calls, as <see cref="BuildLending"/>.</summary>
internal static class BuildArguments
{
    public static BuildLending Read(BuildTokens tokens, CallSight sight, string called, BuildParameter[] parameters, int index)
    {
        tokens.Expect("(");
        return ReadTail(tokens, sight, called, parameters, index, leadingComma: false);
    }

    /// <summary>Reads <paramref name="parameters"/> until <c>);</c>, optionally expecting a leading comma (after draw targets).</summary>
    public static BuildLending ReadTail(BuildTokens tokens, CallSight sight, string called, BuildParameter[] parameters, int index, bool leadingComma)
    {
        var numbers = new List<BuildExpression>();
        var buffers = new List<int>();
        var blocks = new List<BuildBundle>();
        var passes = new List<int>();
        var images = new List<int>();
        string where = sight.InSchedule ? "the schedule was lent" : "the stack declares";
        for (int k = 0; !tokens.Is(")"); k++)
        {
            if (k > 0 || leadingComma)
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
            if (parameter.IsImage)
            {
                string? part = tokens.Take(".") ? tokens.ExpectName() : null;
                int img = sight.Image(name, part);
                string shown = part is null ? name : $"{name}.{part}";
                if (img < 0)
                    throw new BuildProblem(given.Index, $"{called} takes Image<{parameter.ImageType}> for {parameter.Name}; {shown} isn't an image {where}.");
                if (sight.AllImages[img].Type != parameter.ImageType)
                    throw new BuildProblem(given.Index, $"{called} takes Image<{parameter.ImageType}> for {parameter.Name}; {shown} holds {sight.AllImages[img].Type}.");
                images.Add(img);
                continue;
            }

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
        if (numbers.Count + buffers.Count + blocks.Count + passes.Count + images.Count != parameters.Length)
            throw new BuildProblem(index, BuildCallChecks.Takes(called, parameters));
        return new BuildLending([.. numbers], [.. buffers], [.. blocks], [.. passes], [.. images]);
    }

    /// <summary>
    /// <paramref name="pass"/> as lent: resolves <c>over:</c>, <c>groups:</c> and <c>copies:</c> against lent blocks
    /// (their <c>[Copies]</c> part or a named <c>block.part</c> uint buffer) and lent uint buffers.
    /// </summary>
    public static BuildPass OverLent(BuildPass pass, BuildLending lending, IReadOnlyList<BuildBuffer> buffers)
    {
        if (ResolveCountBuffer(pass, pass.OverName, lending, buffers, "runs over") is var overBuf and >= 0)
            pass = pass with { Over = null, OverBuffer = overBuf };
        if (ResolveCountBuffer(pass, pass.GroupsName, lending, buffers, "runs groups from") is var groupsBuf and >= 0)
            pass = pass with { Groups = null, GroupsBuffer = groupsBuf };
        if (ResolveCountBuffer(pass, pass.CopiesName, lending, buffers, "takes copies from") is var copiesBuf and >= 0)
            pass = pass with { Copies = null, CopiesBuffer = copiesBuf };
        return pass;
    }

    private static int ResolveCountBuffer(BuildPass pass, string? countName, BuildLending lending, IReadOnlyList<BuildBuffer> buffers, string what)
    {
        if (countName is null)
            return -1;
        string[] blocks = [.. pass.Parameters.Where(parameter => parameter.Block is not null).Select(parameter => parameter.Name)];
        if (countName.IndexOf('.') is var dot and > 0)
        {
            string head = countName[..dot], tail = countName[(dot + 1)..];
            if (System.Array.IndexOf(blocks, head) is >= 0 and var bk)
            {
                BuildBundle bundle = lending.Blocks[bk];
                if (bundle.Sizes.ContainsKey(tail))
                    return -1;
                string bufName = $"{bundle.Name}_{tail}";
                int idx = FindBuffer(buffers, bufName);
                if (idx >= 0 && buffers[idx].Type == "uint")
                    return idx;
            }
            return -1;
        }

        if (System.Array.IndexOf(blocks, countName) is >= 0 and var k)
        {
            return lending.Blocks[k].CountIn is { } count
                ? FindBuffer(buffers, count)
                : throw new BuildProblem(pass.Start, $"{pass.Name} {what} {countName}, a {lending.Blocks[k].Type}, which has no count to size by.");
        }

        string[] bufParams = [.. pass.Parameters.Where(parameter => parameter.IsBuffer).Select(parameter => parameter.Name)];
        if (System.Array.IndexOf(bufParams, countName) is >= 0 and var b && buffers[lending.Buffers[b]].Type == "uint")
            return lending.Buffers[b];
        return -1;
    }

    private static int FindBuffer(IReadOnlyList<BuildBuffer> buffers, string name)
    {
        for (int i = 0; i < buffers.Count; i++)
            if (buffers[i].Name == name)
                return i;
        return -1;
    }
}
