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
        IReadOnlyDictionary<string, BuildBundle>? Blocks = null, IReadOnlyDictionary<string, int>? Passes = null);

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
        // A pass the schedule was lent: the caller's own, by the schedule's name for it.
        if (scope.Passes?.GetValueOrDefault(name, -1) is >= 0 and var lentPass)
            return [Call(tokens, scope, null, _passes[lentPass].Name, first)];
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

    /// <summary>A draw's call: an image for each of its outputs (<see cref="DrawOutput"/>), in order (plus an optional <c>[Depth]</c> image and scalar arguments); or <c>frame</c> for a colour shade.</summary>
    private BuildDraw DrawCall(BuildTokens tokens, int pass, BuildToken first) =>
        ReadDrawTargets(tokens, pass, first, allowArgs: true) is var (targets, depth, args) ? new BuildDraw(first.Index, pass, targets, depth, args) : default!;

    private (int[] Targets, int Depth, BuildExpression[] Args) ReadDrawTargets(BuildTokens tokens, int pass, BuildToken first, bool allowArgs = false)
    {
        tokens.Expect("(");
        (_, _, string? shade, DrawOutput[] outputs) = _passes[pass].Draw!.Value;
        int[] targets;
        int depth = -1;
        if (outputs.Length == 0)
        {
            if (tokens.Peek.Text == "frame")
                throw new BuildProblem(tokens.Peek.Index, $"{_passes[pass].Name} is a depth-only draw; pass a [Depth] Image<float> instead of frame.");
            if (tokens.Take("depth")) tokens.Expect(":");
            targets = [];
            depth = Image(tokens, $"{_passes[pass].Name}'s depth", ["d32f", "d24s8"], drawTarget: true);
        }
        else if (tokens.Peek.Text == "frame")
        {
            if (outputs is not [{ Type: "float4" }])
                throw new BuildProblem(tokens.Peek.Index, $"{shade} writes {outputs.Length} images; only one colour (float4, and maybe a depth) can be drawn onto the frame.");
            tokens.Next();
            targets = [BuildDraw.Frame];
        }
        else
        {
            targets = new int[outputs.Length];
            for (int k = 0; k < outputs.Length; k++)
            {
                if (k > 0) tokens.Expect(",");
                targets[k] = Image(tokens, outputs[k].For(shade!), outputs[k].Formats, drawTarget: true);
                if (k > 0 && Images[targets[k]].Size != Images[targets[0]].Size)
                    throw new BuildProblem(first.Index, $"{_passes[pass].Name} draws into {Images[targets[0]].Name} and {Images[targets[k]].Name}, which have different sizes; all targets of one draw must share one size.");
            }
            if (tokens.Is(","))
            {
                bool namedDepth = tokens.PeekAt(1).Text == "depth" && tokens.PeekAt(2).Text == ":";
                bool depthImg = !namedDepth && Images.Any(im => im.Name == tokens.PeekAt(1).Text && im.Format is "d32f" or "d24s8");
                if (namedDepth || depthImg)
                {
                    tokens.Next();
                    if (namedDepth) { tokens.Next(); tokens.Expect(":"); }
                    depth = Image(tokens, $"{_passes[pass].Name}'s depth", ["d32f", "d24s8"], drawTarget: true);
                    if (Images[depth].Size != Images[targets[0]].Size)
                        throw new BuildProblem(first.Index, $"{_passes[pass].Name} draws into {Images[targets[0]].Name} and {Images[depth].Name}, which have different sizes; all targets of one draw must share one size.");
                }
            }
        }
        var args = new List<BuildExpression>();
        while (allowArgs && tokens.Take(","))
            args.Add(tokens.Expression());
        tokens.Expect(")"); tokens.Expect(";");
        int expected = allowArgs ? _passes[pass].Parameters.Length : 0;
        if (args.Count != expected)
            throw new BuildProblem(first.Index, $"{_passes[pass].Name} takes {expected} argument{(expected == 1 ? "" : "s")}, not {args.Count}.");
        return (targets, depth, [.. args]);
    }

    /// <summary>An image named for <paramref name="what"/>; a draw target (<paramref name="drawTarget"/>) can't be <c>[View]</c> or <c>[Shared]</c>.</summary>
    private int Image(BuildTokens tokens, string what, string[] formats, bool drawTarget = false)
    {
        BuildToken given = tokens.Peek;
        string name = tokens.ExpectName();
        int image = Images.ToList().FindIndex(declared => declared.Name == name);
        if (image < 0)
            throw new BuildProblem(given.Index, $"{what}: {name} isn't an Image this graph declares.");
        if (!formats.Contains(Images[image].Format))
        {
            string expected = formats is ["d32f", ..] ? "a [Depth] or [DepthStencil] Image<float>" : $"an Image<{Texel.Named(formats[0])?.Type}>";
            throw new BuildProblem(given.Index, $"{what} is {expected}; {name} is {Describe(Images[image])}.");
        }
        if (drawTarget && Images[image].View)
            throw new BuildProblem(given.Index, $"{what}: {name} is a [View], drawn by the host from the canvas; nothing in the graph writes it.");
        if (drawTarget && Images[image].Shared)
            throw new BuildProblem(given.Index, $"{what}: a draw renders over the item's box, and {name} is [Shared], the screen's; write it from a [Pixels] pass at i.pixel.");
        return image;
    }

    /// <summary>How an image's declaration reads: <c>an Image&lt;float&gt;</c>, <c>a [Compact] Image&lt;float&gt;</c>.</summary>
    private static string Describe(BuildImage image) => image.Depth ? "a [Depth] Image<float>"
        : Texel.All.FirstOrDefault(texel => texel.Format == image.Format && texel.Type == image.Type) is { Precision: { } precision }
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
            return new BuildCall(first.Index, own, BuildArguments.Read(tokens, Sight(scope), called, _passes[own].Parameters, first.Index).Numbers);
        }

        if (library.Passes.FirstOrDefault(pass => pass.Name == name) is { } declared)
        {
            BuildLending lending = BuildArguments.Read(tokens, Sight(scope), called, declared.Parameters, first.Index);
            return new BuildCall(first.Index, Lent(declared, library, lending, scope.Site >= 0 ? scope.Site : first.Index), lending.Numbers);
        }

        if (library.Schedules.FirstOrDefault(schedule => schedule.Name == name) is { } inlined)
            return Inline(library, inlined, BuildArguments.Read(tokens, Sight(scope), called, inlined.Parameters, first.Index), called, scope, first.Index);

        throw new BuildProblem(first.Index, $"the library {library.Name} has no pass or schedule {name}.");
    }

    /// <summary>
    /// A library schedule's body read where it is called, its parameters bound to what the call lends: buffers, blocks and
    /// the caller's passes by the schedule's names for them, numbers as the walk's variables.
    /// </summary>
    private BuildInline Inline(StackLibrary library, LibrarySchedule inlined, BuildLending lending, string called, Scope scope, int index)
    {
        if (scope.Depth >= MaxDepth)
            throw new BuildProblem(index, $"library schedules call each other more than {MaxDepth} deep.");
        var buffers = new Dictionary<string, int>();
        var blocks = new Dictionary<string, BuildBundle>();
        var passes = new Dictionary<string, int>();
        int buffer = 0, block = 0, pass = 0;
        foreach (BuildParameter parameter in inlined.Parameters)
            if (parameter.IsBuffer)
                buffers[parameter.Name] = lending.Buffers[buffer++];
            else if (parameter.Block is not null)
                blocks[parameter.Name] = lending.Blocks[block++];
            else if (parameter.Pass)
                passes[parameter.Name] = lending.Passes[pass++];
        List<BuildStep> body;
        try
        {
            body = Steps(library.Code, inlined.Body.Start, inlined.Body.End,
                new Scope(library, buffers, scope.Depth + 1, scope.Site >= 0 ? scope.Site : index, blocks, passes));
        }
        catch (BuildProblem problem)
        {
            throw new BuildProblem(index, $"in {called}: {problem.Message}");
        }

        string[] numbers = [.. inlined.Parameters.Where(parameter => parameter.IsNumber).Select(parameter => parameter.Name)];
        return new BuildInline(index, library, called, numbers, lending.Numbers, [.. body]);
    }

    /// <summary>
    /// A library pass or schedule called on a declared block: <c>sparks.blow(wind)</c> is <c>particles.blow(sparks, wind)</c>,
    /// the block standing in for the first block parameter. It is found in any library module.
    /// </summary>
    private BuildStep BlockCall(BuildTokens tokens, Scope scope, BuildBundle block, string name, BuildToken first)
    {
        string called = $"{block.Name}.{name}";
        List<(StackLibrary Library, BuildPass? Pass, LibrarySchedule? Schedule)> found = StackLibrary.On(block.Block.Name, name);
        if (found is not [var (library, declared, schedule)])
            throw new BuildProblem(first.Index, found.Count > 1
                ? $"{called} is {string.Join(" and ", found.Select(pass => pass.Library.Name))}'s: call it {found[0].Library.Name}.{name}({block.Name}, …)."
                : BuildCallChecks.NoPass(block, name));
        BuildParameter[] parameters = declared?.Parameters ?? schedule!.Parameters;
        int front = System.Array.FindIndex(parameters, parameter => parameter.Block is not null);
        BuildCallChecks.Block(block, parameters[front], called, first.Index);
        BuildLending rest = BuildArguments.Read(tokens, Sight(scope), called, [.. parameters.Where((_, k) => k != front)], first.Index);
        BuildLending lending = rest with { Blocks = [block, .. rest.Blocks] };
        return declared is not null
            ? new BuildCall(first.Index, Lent(declared, library, lending, scope.Site >= 0 ? scope.Site : first.Index), lending.Numbers)
            : Inline(library, schedule!, lending, called, scope, first.Index);
    }

    /// <summary>A library schedule called from a front end's plan (<see cref="BuildBlockCall"/>), read as if called at the top of <c>graph()</c>.</summary>
    private BuildInline Inline(StackLibrary library, LibrarySchedule schedule, BuildLending lending, string called, int index) =>
        Inline(library, schedule, lending, called, new Scope(null, null, 0), index);

    private int Lent(BuildPass declared, StackLibrary library, BuildLending lending, int site) =>
        BuildBlockCall.Lent(declared, library, lending, site, _passes, Buffers);

    /// <summary>The block a schedule names: the stack's own declaration, or in a library schedule one it was lent.</summary>
    private BuildBundle? BlockNamed(Scope scope, string name) => scope.Library is null
        ? Bundles.FirstOrDefault(bundle => bundle.Name == name)
        : scope.Blocks?.GetValueOrDefault(name);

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
            if (pass < 0)
                throw new BuildProblem(given.Index, $"{block.Name}.run picks between the stack's own [Pass], [Pixels], [Draw] or [MeshDraw] passes; {name} isn't one.");
            if (_passes[pass].Parameters.Length > 0)
                throw new BuildProblem(given.Index, $"{name} takes arguments; the passes {block.Name}.run picks between share their values, so they take none.");
            if (picked.Count > 0)
                CheckPickedMatch(block.Name, _passes[picked[0]], _passes[pass], given.Index);
            if (picked.Contains(pass))
                throw new BuildProblem(given.Index, $"{block.Name}.run names {name} twice.");
            picked.Add(pass);
        }

        tokens.Expect(")");
        if (picked.Count is 0 or > BuildPicked.MostPasses)
            throw new BuildProblem(first.Index, $"{block.Name}.run picks between 1 and {BuildPicked.MostPasses} passes.");
        int[]? targets = null;
        int depth = -1;
        if (_passes[picked[0]].Draw is not null)
            (targets, depth, _) = ReadDrawTargets(tokens, picked[0], first);
        else
            tokens.Expect(";");
        return new BuildPicked(first.Index, Buffers.ToList().FindIndex(buffer => buffer.Bundle == block.Name), [.. picked], targets, depth);
    }

    private static void CheckPickedMatch(string block, BuildPass first, BuildPass other, int at)
    {
        int KindOf(BuildPass p) => p.Mesh is not null ? 3 : p.Draw is not null ? 2 : p.Pixels is not null ? 1 : 0;
        if (KindOf(first) != KindOf(other))
            throw new BuildProblem(at, $"{block}.run can't mix [Pass], [Pixels], [Draw] and [MeshDraw] passes in one set.");
        if (first.Pixels is not null && first.OverImage != other.OverImage)
            throw new BuildProblem(at, $"{block}.run's [Pixels] passes must run over the same target (box or over: image).");
        if (first.Draw is { Outputs: var a } && other.Draw is { Outputs: var b } && !a.Select(o => o.Type).SequenceEqual(b.Select(o => o.Type)))
            throw new BuildProblem(at, $"{block}.run's draws must write the same output types.");
    }

    /// <summary>The passes of every picked step, however deep in loops, branches and inlined schedules: each set shares one binding layout.</summary>
    public IReadOnlyList<int[]> PickedSets => [.. PickedIn(Schedule)];

    private static IEnumerable<int[]> PickedIn(IEnumerable<BuildStep> steps) => steps.SelectMany(step => step switch
    {
        BuildPicked picked => [picked.Passes],
        BuildLoop loop => PickedIn(loop.Body),
        BuildBranch branch => PickedIn(branch.Yes).Concat(PickedIn(branch.No)),
        BuildInline inline => PickedIn(inline.Body),
        _ => [],
    });
    private CallSight Sight(Scope scope) => new(Buffers,
        name => scope.Lent is { } lent ? lent.GetValueOrDefault(name, -1) : Buffers.ToList().FindIndex(declared => declared.Name == name),
        name => BlockNamed(scope, name),
        name => scope.Library is null ? _passes.FindIndex(pass => pass.Library is null && pass.Name == name && pass.Draw is null && pass.Pixels is null)
            : scope.Passes?.GetValueOrDefault(name, -1) ?? -1,
        scope.Library is not null);
}
