using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>A BUILD brick's schedule: <c>build()</c> read into steps, and walked on the CPU each frame into the passes to dispatch.</summary>
public sealed partial class StackBuild
{
    /// <summary>How deep library schedules may call each other.</summary>
    private const int MaxDepth = 16;

    /// <summary>
    /// Where a schedule is being read: the brick's <c>build()</c> (no library, buffers named as the
    /// brick declares them) or a library's schedule (its own passes in sight, its buffer
    /// parameters bound to the brick buffers the call lent). <paramref name="Site"/> is where in the
    /// brick the outermost library call sits: what a library pass's compile errors point at.
    /// </summary>
    private sealed record Scope(StackLibrary? Library, IReadOnlyDictionary<string, int>? Lent, int Depth, int Site = -1,
        IReadOnlyDictionary<string, BuildBundle>? Blocks = null);

    private List<BuildStep> ReadSchedule()
    {
        int open = _code.IndexOf('{', _schedule.Start);
        return Steps(_code, open + 1, _schedule.End - 1, new Scope(null, null, 0));
    }

    private List<BuildStep> Steps(string code, int start, int end, Scope scope)
    {
        var tokens = new BuildTokens(code[start..end], start);
        var steps = new List<BuildStep>();
        try
        {
            while (!tokens.AtEnd)
                steps.AddRange(Statement(tokens, scope));
        }
        catch (System.FormatException problem)
        {
            throw new BuildProblem(tokens.Peek.Index, $"build() lists passes: calls, lets, for loops and ifs over constants and uniforms ({problem.Message}).");
        }

        return steps;
    }

    private BuildStep[] Statement(BuildTokens tokens, Scope scope)
    {
        BuildToken first = tokens.Peek;
        if (tokens.Take(";"))
            return [];
        if (tokens.Take("{"))
        {
            var steps = new List<BuildStep>();
            while (!tokens.Take("}"))
                steps.AddRange(Statement(tokens, scope));
            return [.. steps];
        }

        if (tokens.Take("if"))
        {
            tokens.Expect("(");
            BuildExpression test = tokens.Expression();
            tokens.Expect(")");
            BuildStep[] yes = Statement(tokens, scope);
            BuildStep[] no = tokens.Take("else") ? Statement(tokens, scope) : [];
            return [new BuildBranch(first.Index, test, yes, no)];
        }

        if (tokens.Take("for"))
            return [Loop(tokens, scope, first)];

        if (tokens.Peek.Text is "uint" or "int" or "float" or "bool")
        {
            tokens.Next();
            string variable = tokens.ExpectName();
            tokens.Expect("=");
            BuildExpression value = tokens.Expression();
            tokens.Expect(";");
            return [new BuildLet(first.Index, variable, value)];
        }

        string name = tokens.ExpectName();
        if (name == "present" && scope.Library is null && tokens.Is("("))
            return [Present(tokens, first)];
        StackLibrary? library = scope.Library;
        if (tokens.Take("."))
        {
            if (BlockNamed(scope, name) is { } block)
            {
                string verb = tokens.ExpectName();
                return [block.Block.Name == BuildPicked.Block && verb == "run" ? Picked(tokens, block, first) : BlockCall(tokens, scope, block, verb, first)];
            }
            library = Library(name, first.Index);
            name = tokens.ExpectName();
        }

        return [Call(tokens, scope, library, name, first)];
    }

    /// <summary><c>present(colour)</c> or <c>present(colour, depth)</c>: images the graph declares, the colour four channels, the depth one float.</summary>
    private BuildPresent Present(BuildTokens tokens, BuildToken first)
    {
        tokens.Expect("(");
        int colour = Image(tokens, "the colour to show", ["rgba16f", "rgba8", "rgba32f"]);
        int depth = -1;
        if (tokens.Take(","))
            depth = Image(tokens, "its depth, pixels into the screen", ["r32f", "r16f"]);
        tokens.Expect(")");
        tokens.Expect(";");
        return new BuildPresent(first.Index, colour, depth);
    }

    /// <summary>A draw's call: an image for each of its outputs (<see cref="DrawOutput"/>), in order; or <c>frame</c> for a colour shade.</summary>
    private BuildDraw DrawCall(BuildTokens tokens, int pass, BuildToken first)
    {
        tokens.Expect("(");
        (_, _, string shade, DrawOutput[] outputs) = _passes[pass].Draw!.Value;
        // Onto the frame: an exit, drawn in the job's pass where the item is placed.
        if (tokens.Peek.Text == "frame")
        {
            if (outputs is not [{ Type: "float4" }])
                throw new BuildProblem(tokens.Peek.Index, $"{shade} writes {outputs.Length} images; only one colour (float4, and maybe a depth) can be drawn onto the frame.");
            tokens.Next();
            tokens.Expect(")");
            tokens.Expect(";");
            return new BuildDraw(first.Index, pass, [BuildDraw.Frame]);
        }

        var targets = new int[outputs.Length];
        for (int k = 0; k < outputs.Length; k++)
        {
            if (k > 0)
                tokens.Expect(",");
            targets[k] = Image(tokens, outputs[k].For(shade), outputs[k].Formats, box: true);
        }

        tokens.Expect(")");
        tokens.Expect(";");
        return new BuildDraw(first.Index, pass, targets);
    }

    /// <summary>An image named for <paramref name="what"/>; a draw's (<paramref name="box"/>) must be the item's box's size, as its depth is.</summary>
    private int Image(BuildTokens tokens, string what, string[] formats, bool box = false)
    {
        BuildToken given = tokens.Peek;
        string name = tokens.ExpectName();
        int image = Images.ToList().FindIndex(declared => declared.Name == name);
        if (image < 0)
            throw new BuildProblem(given.Index, $"{what}: {name} isn't an Image this graph declares.");
        if (!formats.Contains(Images[image].Format))
            throw new BuildProblem(given.Index, $"{what} is an Image<{Texel.Named(formats[0])?.Type}>; {name} is {Describe(Images[image])}.");
        if (box && Images[image].View)
            throw new BuildProblem(given.Index, $"{what}: {name} is a [View], drawn by the host from the canvas; nothing in the graph writes it.");
        if (box && Images[image].Shared)
            throw new BuildProblem(given.Index, $"{what}: a draw renders over the item's box, and {name} is [Shared], the screen's; write it from a [Pixels] pass at i.pixel.");
        if (box && !Images[image].Size.Box)
            throw new BuildProblem(given.Index, $"{what}: a draw renders over the item's box, so {name} must be the box's size, not scaled or fixed.");
        return image;
    }

    /// <summary>How an image's declaration reads: <c>an Image&lt;float&gt;</c>, <c>a [Compact] Image&lt;float&gt;</c>.</summary>
    private static string Describe(BuildImage image) =>
        Texel.All.FirstOrDefault(texel => texel.Format == image.Format && texel.Type == image.Type) is { Precision: { } precision }
            ? $"a [{precision}] Image<{image.Type}>"
            : $"an Image<{image.Type}>";

    private BuildLoop Loop(BuildTokens tokens, Scope scope, BuildToken first)
    {
        tokens.Expect("(");
        if (tokens.Peek.Text is "uint" or "int")
            tokens.Next();
        string variable = tokens.ExpectName();
        tokens.Expect("=");
        BuildExpression start = tokens.Expression();
        tokens.Expect(";");
        BuildExpression test = tokens.Expression();
        tokens.Expect(";");
        BuildExpression? by = null;
        string op;
        if (tokens.Is("++") || tokens.Is("--"))
        {
            op = tokens.Next().Text;
            if (tokens.ExpectName() != variable)
                throw new System.FormatException($"the loop steps {variable}");
        }
        else
        {
            if (tokens.ExpectName() != variable)
                throw new System.FormatException($"the loop steps {variable}");
            op = tokens.Next().Text;
            if (op is not ("++" or "--"))
            {
                if (op is not ("+=" or "-=" or "*=" or "/=" or "<<=" or ">>="))
                    throw new System.FormatException($"a loop steps with ++, --, +=, -=, *=, /=, <<= or >>=, not {op}");
                by = tokens.Expression();
            }
        }

        tokens.Expect(")");
        return new BuildLoop(first.Index, variable, start, test, op, by, Statement(tokens, scope));
    }

    private static StackLibrary Library(string name, int index)
    {
        try
        {
            return StackLibrary.Named(name)
                   ?? throw new BuildProblem(index, $"no library module {name} ships passes: a library pass is [Pass] in a module under Library, called as {name}.pass(…).");
        }
        catch (BuildProblem problem) when (problem.Index != index)
        {
            throw new BuildProblem(index, $"the library {name} is written wrong: {problem.Message}");
        }
    }

    private BuildStep Call(BuildTokens tokens, Scope scope, StackLibrary? library, string name, BuildToken first)
    {
        string called = library is null ? name : $"{library.Name}.{name}";
        if (library is null)
        {
            int own = _passes.FindIndex(pass => pass.Library is null && pass.Name == name);
            if (own < 0)
                throw new BuildProblem(first.Index, $"{name} isn't a pass: mark it [Pass(threads, over: n)], or call only passes in build().");
            if (_passes[own].Draw is not null)
                return DrawCall(tokens, own, first);
            BuildExpression[] arguments = Arguments(tokens, scope, called, _passes[own].Parameters, first.Index, out _, out _);
            return new BuildCall(first.Index, own, arguments);
        }

        if (library.Passes.FirstOrDefault(pass => pass.Name == name) is { } declared)
        {
            BuildExpression[] arguments = Arguments(tokens, scope, called, declared.Parameters, first.Index, out int[] bound, out BuildBundle[] blocks);
            return new BuildCall(first.Index, Lent(declared, library, bound, blocks, scope.Site >= 0 ? scope.Site : first.Index), arguments);
        }

        if (library.Schedules.FirstOrDefault(schedule => schedule.Name == name) is { } inlined)
        {
            if (scope.Depth >= MaxDepth)
                throw new BuildProblem(first.Index, $"library schedules call each other more than {MaxDepth} deep.");
            BuildExpression[] arguments = Arguments(tokens, scope, called, inlined.Parameters, first.Index, out int[] bound, out _);
            BuildParameter[] buffers = [.. inlined.Parameters.Where(parameter => parameter.IsBuffer)];
            var lent = new Dictionary<string, int>();
            for (int k = 0; k < buffers.Length; k++)
                lent[buffers[k].Name] = bound[k];
            List<BuildStep> body;
            try
            {
                body = Steps(library.Code, inlined.Body.Start, inlined.Body.End, new Scope(library, lent, scope.Depth + 1, scope.Site >= 0 ? scope.Site : first.Index));
            }
            catch (BuildProblem problem)
            {
                throw new BuildProblem(first.Index, $"in {called}: {problem.Message}");
            }

            string[] numbers = [.. inlined.Parameters.Where(parameter => !parameter.IsBuffer).Select(parameter => parameter.Name)];
            return new BuildInline(first.Index, library, called, numbers, arguments, [.. body]);
        }

        throw new BuildProblem(first.Index, $"the library {library.Name} has no pass or schedule {name}.");
    }

    /// <summary>
    /// A library pass called on a declared block: <c>sparks.blow(wind)</c> is <c>particles.blow(sparks, wind)</c>, the
    /// block standing in for the pass's first block parameter. The pass is found in any library module.
    /// </summary>
    private BuildCall BlockCall(BuildTokens tokens, Scope scope, BuildBundle block, string name, BuildToken first)
    {
        BlockType type = block.Block;
        string called = $"{block.Name}.{name}";
        List<(StackLibrary Library, BuildPass Pass)> found = StackLibrary.PassesOn(type.Name, name);
        if (found is not [var (library, declared)])
            throw new BuildProblem(first.Index, found.Count > 1
                ? $"{called} is a pass of {string.Join(" and ", found.Select(pass => pass.Library.Name))}: call it {found[0].Library.Name}.{name}({block.Name}, …)."
                : BuildCallChecks.NoPass(block, name));
        int front = System.Array.FindIndex(declared.Parameters, parameter => !parameter.IsNumber);
        BuildParameter[] rest = [.. declared.Parameters.Where((_, k) => k != front)];
        BuildCallChecks.Block(block, declared.Parameters[front], called, first.Index);
        BuildExpression[] arguments = Arguments(tokens, scope, called, rest, first.Index, out int[] bound, out BuildBundle[] blocks);
        return new BuildCall(first.Index, Lent(declared, library, bound, [block, .. blocks], first.Index), arguments);
    }

    /// <summary>The library pass as lent these buffers and blocks: one pass for each distinct lending, made on first use.</summary>
    private int Lent(BuildPass declared, StackLibrary library, int[] bound, BuildBundle[] blocks, int site)
    {
        int at = _passes.FindIndex(pass => pass.Library == library && pass.Name == declared.Name && pass.Bound.SequenceEqual(bound)
            && pass.Blocks.SequenceEqual(blocks));
        if (at >= 0)
            return at;
        _passes.Add(declared with { Library = library, Bound = bound, Blocks = blocks, Start = site, End = site });
        return _passes.Count - 1;
    }

    /// <summary>The block a schedule names: the stack's own declaration, or in a library schedule one it was lent.</summary>
    private BuildBundle? BlockNamed(Scope scope, string name) => scope.Library is null
        ? Bundles.FirstOrDefault(bundle => bundle.Name == name)
        : scope.Blocks?.GetValueOrDefault(name);

    /// <summary>
    /// <c>next.run(warm, cool);</c>: the stack's own compute passes a <c>Commands</c> block's commands pick between. They take
    /// no arguments, as they run on the values the set shares.
    /// </summary>
    private BuildPicked Picked(BuildTokens tokens, BuildBundle block, BuildToken first)
    {
        tokens.Expect("(");
        var picked = new List<int>();
        while (!tokens.Is(")"))
        {
            if (picked.Count > 0)
                tokens.Expect(",");
            BuildToken given = tokens.Peek;
            string name = tokens.ExpectName();
            int pass = _passes.FindIndex(pass => pass.Library is null && pass.Name == name);
            if (pass < 0 || _passes[pass].Draw is not null || _passes[pass].Pixels is not null)
                throw new BuildProblem(given.Index, $"{block.Name}.run picks between the stack's own [Pass]es; {name} isn't one.");
            if (_passes[pass].Parameters.Length > 0)
                throw new BuildProblem(given.Index, $"{name} takes arguments; the passes {block.Name}.run picks between share their values, so they take none.");
            if (picked.Contains(pass))
                throw new BuildProblem(given.Index, $"{block.Name}.run names {name} twice.");
            picked.Add(pass);
        }

        tokens.Expect(")");
        tokens.Expect(";");
        if (picked.Count is 0 or > BuildPicked.MostPasses)
            throw new BuildProblem(first.Index, $"{block.Name}.run picks between 1 and {BuildPicked.MostPasses} passes.");
        _picked.Add([.. picked]);
        return new BuildPicked(first.Index, Buffers.ToList().FindIndex(buffer => buffer.Bundle == block.Name), [.. picked]);
    }

    private readonly List<int[]> _picked = [];

    /// <summary>Every set of passes a <c>Commands</c> block picks between (<see cref="BuildPicked"/>): each set's passes share one binding layout.</summary>
    public IReadOnlyList<int[]> PickedSets => _picked;

    /// <summary>
    /// A call's arguments: the uints as expressions (returned), the buffers as the brick buffer each
    /// lends (<paramref name="bound"/>, in order), checked against the parameters.
    /// </summary>
    private BuildExpression[] Arguments(BuildTokens tokens, Scope scope, string called, BuildParameter[] parameters, int index, out int[] bound,
        out BuildBundle[] blocks)
    {
        tokens.Expect("(");
        var numbers = new List<BuildExpression>();
        var buffers = new List<int>();
        var lentBlocks = new List<BuildBundle>();
        for (int k = 0; !tokens.Is(")"); k++)
        {
            if (k > 0)
                tokens.Expect(",");
            if (k >= parameters.Length)
                throw new BuildProblem(index, BuildCallChecks.Takes(called, parameters));
            if (parameters[k].IsNumber)
            {
                numbers.Add(tokens.Expression());
                continue;
            }

            BuildToken given = tokens.Peek;
            string name = tokens.ExpectName();
            if (parameters[k].Block is not null)
            {
                BuildBundle block = BlockNamed(scope, name)
                    ?? throw new BuildProblem(given.Index, $"{called} takes a {parameters[k].Block} for {parameters[k].Name}; {name} isn't a block {(scope.Library is null ? "the stack declares" : "the schedule was lent")}.");
                BuildCallChecks.Block(block, parameters[k], called, given.Index);
                lentBlocks.Add(block);
                continue;
            }

            int buffer = scope.Lent is { } lent
                ? lent.GetValueOrDefault(name, -1)
                : Buffers.ToList().FindIndex(declared => declared.Name == name);
            if (buffer < 0)
                throw new BuildProblem(given.Index, $"{called} takes a buffer for {parameters[k].Name}; {name} isn't one {(scope.Lent is null ? "the stack declares" : "the schedule was lent")}.");
            if (BuildCallChecks.Element(Buffers[buffer].Type) != BuildCallChecks.Element(parameters[k].BufferType!))
                throw new BuildProblem(given.Index,
                    $"{called} takes List<{parameters[k].BufferType}> for {parameters[k].Name}; {Buffers[buffer].Name} holds {Buffers[buffer].Type}.");
            buffers.Add(buffer);
        }

        tokens.Expect(")");
        tokens.Expect(";");
        if (numbers.Count + buffers.Count + lentBlocks.Count != parameters.Length)
            throw new BuildProblem(index, BuildCallChecks.Takes(called, parameters));
        bound = [.. buffers];
        blocks = [.. lentBlocks];
        return [.. numbers];
    }
}
