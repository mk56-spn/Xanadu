using System;
using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>
/// A front end's call of a library pass or schedule on a declared block (<c>world.flush</c>, <c>motif.rebuild(make)</c>,
/// <c>ui.run(view)</c>, <c>stage.draw(rig, ui)</c>): turned into a <see cref="BuildCall"/>, <see cref="BuildDraw"/>, or
/// inlined <see cref="BuildInline"/> once all bundles, buffers and images exist.
/// </summary>
internal sealed record BuildBlockCall(int Index, string Block, string Verb, string[]? RawArgs = null,
    IReadOnlyDictionary<string, int>? LentPasses = null) : BuildStep(Index)
{
    public static List<BuildStep> Resolved(List<BuildStep> steps, IReadOnlyList<BuildBundle> bundles, List<BuildPass> passes,
        IReadOnlyList<BuildBuffer> buffers, IReadOnlyList<BuildImage> images,
        Func<StackLibrary, LibrarySchedule, BuildLending, string, int, BuildInline> inline)
    {
        BuildStep One(BuildStep step) => step switch
        {
            BuildBlockCall call => call.Resolve(bundles, passes, buffers, images, inline),
            BuildBranch branch => branch with { Yes = [.. branch.Yes.Select(One)], No = [.. branch.No.Select(One)] },
            BuildLoop loop => loop with { Body = [.. loop.Body.Select(One)] },
            _ => step,
        };
        return [.. steps.Select(One)];
    }

    private BuildStep Resolve(IReadOnlyList<BuildBundle> bundles, List<BuildPass> passes, IReadOnlyList<BuildBuffer> buffers,
        IReadOnlyList<BuildImage> images, Func<StackLibrary, LibrarySchedule, BuildLending, string, int, BuildInline> inline)
    {
        BuildBundle block = bundles.FirstOrDefault(bundle => bundle.Name == Block)
            ?? throw new BuildProblem(Index, $"{Block}.{Verb} calls on {Block}, which the stack doesn't declare.");
        string called = $"{Block}.{Verb}";
        List<(StackLibrary Library, BuildPass? Pass, LibrarySchedule? Schedule)> found = StackLibrary.On(block.Block.Name, Verb);
        if (found is not [var (library, declared, schedule)])
            throw new BuildProblem(Index, found.Count > 1
                ? $"{called} is {string.Join(" and ", found.Select(p => p.Library.Name))}'s."
                : BuildCallChecks.NoPass(block, Verb));

        BuildParameter[] parameters = declared?.Parameters ?? schedule!.Parameters;
        int front = Array.FindIndex(parameters, parameter => parameter.Block is not null);
        BuildCallChecks.Block(block, parameters[front], called, Index);
        BuildParameter[] rest = [.. parameters.Where((_, k) => k != front)];
        string[] rawArgs = RawArgs ?? [];
        if (rawArgs.Length != rest.Length)
            throw new BuildProblem(Index, $"{called} takes {rest.Length} argument{(rest.Length == 1 ? "" : "s")} ({string.Join(", ", rest.Select(p => p.Name))}); given {rawArgs.Length}.");

        var numbers = new List<BuildExpression>();
        var lentBuffers = new List<int>();
        var lentBlocks = new List<BuildBundle> { block };
        var lentPasses = new List<int>();
        var lentImages = new List<int>();
        for (int k = 0; k < rest.Length; k++)
        {
            BuildParameter parameter = rest[k];
            string arg = rawArgs[k].Trim();
            if (parameter.IsNumber)
            {
                numbers.Add(BuildPasses.ParseAt(arg, Index));
            }
            else if (parameter.Pass)
            {
                if (LentPasses is null || !LentPasses.TryGetValue(arg, out int pass))
                    throw new BuildProblem(Index, $"{called} takes a system for {parameter.Name}; {arg} isn't a system of the stack.");
                lentPasses.Add(pass);
            }
            else if (parameter.Block is not null)
            {
                BuildBundle other = bundles.FirstOrDefault(b => b.Name == arg)
                    ?? throw new BuildProblem(Index, $"{called} takes a {parameter.Block} for {parameter.Name}; {arg} isn't a block the stack declares.");
                BuildCallChecks.Block(other, parameter, called, Index);
                lentBlocks.Add(other);
            }
            else if (parameter.IsImage)
            {
                int img = FindImage(arg, bundles, images);
                if (img < 0)
                    throw new BuildProblem(Index, $"{called} takes Image<{parameter.ImageType}> for {parameter.Name}; {arg} isn't an image the stack declares.");
                if (images[img].Type != parameter.ImageType)
                    throw new BuildProblem(Index, $"{called} takes Image<{parameter.ImageType}> for {parameter.Name}; {arg} holds {images[img].Type}.");
                lentImages.Add(img);
            }
            else
            {
                int buf = FindBuffer(buffers, arg);
                if (buf < 0)
                    throw new BuildProblem(Index, $"{called} takes {parameter.BufferType} for {parameter.Name}; {arg} isn't a buffer/inbox/resource the stack declares.");
                if (BuildCallChecks.Element(buffers[buf].Type) != BuildCallChecks.Element(parameter.BufferType!))
                    throw new BuildProblem(Index, $"{called} takes List<{parameter.BufferType}> for {parameter.Name}; {arg} holds {buffers[buf].Type}.");
                lentBuffers.Add(buf);
            }
        }

        // Insert receiver block at its declared block-parameter slot (usually 0).
        if (front > 0)
        {
            int blockSlot = parameters.Take(front).Count(p => p.Block is not null);
            lentBlocks.RemoveAt(0);
            lentBlocks.Insert(blockSlot, block);
        }

        var lending = new BuildLending([.. numbers], [.. lentBuffers], [.. lentBlocks], [.. lentPasses], [.. lentImages]);
        if (schedule is not null)
            return inline(library, schedule, lending, called, Index);

        int passIndex = Lent(declared!, library, lending, Index, passes, buffers);
        if (declared!.Draw is not null)
            return new BuildDraw(Index, passIndex, [BuildDraw.Frame], -1, lending.Numbers);
        return new BuildCall(Index, passIndex, lending.Numbers);
    }

    private static int FindBuffer(IReadOnlyList<BuildBuffer> buffers, string name)
    {
        for (int i = 0; i < buffers.Count; i++)
            if (buffers[i].Name == name)
                return i;
        return -1;
    }

    private static int FindImage(string name, IReadOnlyList<BuildBundle> bundles, IReadOnlyList<BuildImage> images)
    {
        if (name.IndexOf('.') is var dot and > 0)
            return bundles.FirstOrDefault(b => b.Name == name[..dot])?.Images.GetValueOrDefault(name[(dot + 1)..], -1) ?? -1;
        for (int i = 0; i < images.Count; i++)
            if (images[i].Name == name)
                return i;
        return -1;
    }

    /// <summary>The library pass as lent these buffers, blocks and images: one pass for each distinct lending, made on first use.</summary>
    public static int Lent(BuildPass declared, StackLibrary library, BuildLending lending, int site, List<BuildPass> passes, IReadOnlyList<BuildBuffer> buffers)
    {
        int at = passes.FindIndex(pass => pass.Library == library && pass.Name == declared.Name
            && pass.Bound.SequenceEqual(lending.Buffers)
            && pass.Blocks.SequenceEqual(lending.Blocks)
            && pass.BoundImages.SequenceEqual(lending.Images));
        if (at >= 0)
            return at;
        passes.Add(BuildArguments.OverLent(declared with
        {
            Library = library, Bound = lending.Buffers, Blocks = lending.Blocks, BoundImages = lending.Images, Start = site, End = site,
        }, lending, buffers));
        return passes.Count - 1;
    }
}
