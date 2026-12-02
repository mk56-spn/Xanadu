using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Xanadu.Slang;

/// <summary>A BUILD brick's schedule walked on the CPU each frame into the passes to dispatch.</summary>
public sealed partial class StackBuild
{
    /// <summary>A call's values, in order, held in place: a pass's uint arguments, a draw's targets, what a present shows.</summary>
    [InlineArray(MaxArguments)]
    public struct RunValues
    {
        private uint _first;

        /// <summary>The values given, the rest <paramref name="rest"/>.</summary>
        public static RunValues Of(ReadOnlySpan<uint> given, uint rest = 0)
        {
            var values = new RunValues();
            for (int k = 0; k < MaxArguments; k++)
                values[k] = k < given.Length ? given[k] : rest;
            return values;
        }
    }

    /// <summary>
    /// One pass to dispatch: which, its groups, the elements a thread each (0 for whole groups; a draw's copies), and its call's values: a
    /// pass's arguments, a draw's targets (<see cref="None"/> past its last).
    /// </summary>
    /// <param name="Picked">
    /// Passes the GPU picks (<see cref="BuildPicked"/>): <see cref="Pass"/> is the first of them, and the values are the
    /// commands list's place then every pass's, <see cref="None"/> after; every thread of the groups a command gives runs.
    /// </param>
    public readonly record struct Run(int Pass, uint Groups, uint Over, RunValues Values, bool Picked = false)
    {
        /// <summary>For a <see cref="Picked"/> run, the commands list's place in the buffers.</summary>
        public int Commands => (int)Values[0];

        /// <summary>Where a picked draw's targets start in <see cref="Values"/> (after Commands and up to 8 pass indices).</summary>
        private const int PickedTargetBase = 1 + BuildPicked.MostPasses;

        /// <summary>For a <see cref="Picked"/> run, how many passes it picks between; <see cref="PickedPass"/> gives each.</summary>
        public int PickedCount
        {
            get
            {
                int n = 0;
                while (n < BuildPicked.MostPasses && Values[n + 1] != None)
                    n++;
                return n;
            }
        }

        /// <summary>For a <see cref="Picked"/> run, the place of the <paramref name="k"/>th pass it picks between.</summary>
        public int PickedPass(int k) => (int)Values[k + 1];

        /// <summary>A draw's <paramref name="k"/>th target; <see cref="None"/> past its last.</summary>
        public uint Target(int k)
        {
            int slot = Picked ? PickedTargetBase + k : k;
            return slot < MaxArguments ? Values[slot] : None;
        }

        /// <summary>A draw's explicit <c>[Depth]</c> hardware depth target, or <see cref="None"/> when using the pooled depth.</summary>
        public uint DepthTarget => Values[(Picked ? PickedTargetBase : 0) + DrawOutput.Most];

        /// <summary>Where a draw's scalar arguments start in <see cref="Values"/> (after up to 4 colour targets and optional depth).</summary>
        public const int DrawArgBase = DrawOutput.Most + 1;

        /// <summary>The most scalar arguments a draw call carries.</summary>
        public const int MaxDrawArguments = 8;

        /// <summary>A draw's <paramref name="k"/>th scalar argument (uint bits).</summary>
        public uint DrawArg(int k) => Values[DrawArgBase + k];

        /// <summary>No image.</summary>
        public const uint None = uint.MaxValue;

        /// <summary>The frame, as a draw's target: the draw is an exit.</summary>
        public const uint Frame = uint.MaxValue - 1;

        /// <summary>Whether it is a draw onto the frame.</summary>
        public bool OntoFrame => Target(0) == Frame;

        /// <summary>A draw's copies, from its <c>copies:</c> (1 without one); a draw counted on the GPU ignores it.</summary>
        public uint Copies => Over;
    }

    /// <summary>
    /// This frame's passes in order, the uniforms read through <paramref name="uniform"/> (null for
    /// a name that isn't one); appended to <paramref name="runs"/>. Throws <see cref="BuildProblem"/>
    /// for a schedule that can't run: a name nothing knows, too many passes, a loop that doesn't end.
    /// </summary>
    public void Walk(Func<string, BuildValue?> uniform, List<Run> runs)
    {
        var variables = new Dictionary<string, BuildValue>();
        BuildValue? Lookup(string name) =>
            variables.TryGetValue(name, out BuildValue value) ? value : uniform(name) ?? Constant(name);
        Walk(Schedule, Lookup, Lookup, variables, runs);
    }

    /// <param name="stack">The stack's own names, for its own passes a library schedule was lent: they size themselves there.</param>
    private void Walk(IReadOnlyList<BuildStep> steps, Func<string, BuildValue?> lookup, Func<string, BuildValue?> stack,
        Dictionary<string, BuildValue> variables, List<Run> runs)
    {
        foreach (BuildStep step in steps)
        {
            switch (step)
            {
                case BuildCall call:
                    runs.Add(Dispatch(call, lookup, stack, runs.Count));
                    break;
                case BuildLet let:
                    variables[let.Variable] = BuildPasses.Evaluate(let.Value, let.Index, lookup);
                    break;
                case BuildBranch branch:
                    Walk(BuildPasses.Evaluate(branch.Test, branch.Index, lookup).IsTrue ? branch.Yes : branch.No, lookup, stack, variables, runs);
                    break;
                case BuildLoop loop:
                    WalkLoop(loop, lookup, stack, variables, runs);
                    break;
                case BuildInline inline:
                    WalkInline(inline, lookup, stack, runs);
                    break;
                case BuildDraw draw:
                    if (runs.Count >= MaxCalls)
                        throw new BuildProblem(draw.Index, $"graph() runs more than {MaxCalls} passes a frame.");
                    // Over is the copies drawn; a draw counted on the GPU reads them there.
                    BuildPass drawn = Passes[draw.Pass];
                    uint copies = drawn.Copies is { } n ? (uint)Math.Max(0, BuildPasses.Evaluate(n, drawn.Start, lookup).Long) : 1;
                    runs.Add(new Run(draw.Pass, 0, copies, Targets(draw, drawn, lookup)));
                    break;
                case BuildPicked picked:
                    if (runs.Count >= MaxCalls)
                        throw new BuildProblem(picked.Index, $"graph() runs more than {MaxCalls} passes a frame.");
                    runs.Add(Picked(picked));
                    break;
                case BuildPresent present:
                    // Lowered to a draw before anything compiles (PresentDraws): one still here was never compiled.
                    throw new BuildProblem(present.Index, "present runs as a draw: compile the stack, which lowers it.");
            }
        }
    }

    /// <summary>A run the GPU picks: the commands' list then the passes (and draw targets for picked draws).</summary>
    private static Run Picked(BuildPicked picked)
    {
        RunValues values = RunValues.Of([], Run.None);
        values[0] = (uint)picked.Commands;
        for (int k = 0; k < picked.Passes.Length; k++)
            values[k + 1] = (uint)picked.Passes[k];
        if (picked.Targets is { } targets)
        {
            int targetBase = 1 + BuildPicked.MostPasses;
            for (int k = 0; k < targets.Length; k++)
                values[targetBase + k] = targets[k] == BuildDraw.Frame ? Run.Frame : (uint)targets[k];
            if (picked.Depth >= 0)
                values[targetBase + DrawOutput.Most] = (uint)picked.Depth;
        }
        return new Run(picked.Passes[0], 1, uint.MaxValue, values, Picked: true);
    }

    /// <summary>A draw's colour targets in order, <see cref="Run.None"/> past its last, optional depth target at <see cref="DrawOutput.Most"/>, and scalar args after.</summary>
    private static RunValues Targets(BuildDraw draw, BuildPass drawn, Func<string, BuildValue?> lookup)
    {
        RunValues values = RunValues.Of([], Run.None);
        for (int k = 0; k < draw.Targets.Length; k++)
            values[k] = draw.Targets[k] == BuildDraw.Frame ? Run.Frame : (uint)draw.Targets[k];
        if (draw.Depth >= 0)
            values[DrawOutput.Most] = (uint)draw.Depth;
        BuildExpression[] args = draw.Args;
        for (int k = 0; k < args.Length; k++)
        {
            BuildValue value = BuildPasses.Evaluate(args[k], draw.Index, lookup);
            values[Run.DrawArgBase + k] = k < drawn.Floats.Length && drawn.Floats[k]
                ? BitConverter.SingleToUInt32Bits((float)value.Number)
                : (uint)value.Long;
        }
        return values;
    }

    private Run Dispatch(BuildCall call, Func<string, BuildValue?> lookup, Func<string, BuildValue?> stack, int count)
    {
        if (count >= MaxCalls)
            throw new BuildProblem(call.Index, $"build() runs more than {MaxCalls} passes a frame.");
        BuildPass pass = Passes[call.Pass];
        Span<uint> args = stackalloc uint[MaxArguments];
        Span<BuildValue> values = stackalloc BuildValue[MaxArguments];
        for (int k = 0; k < call.Arguments.Length; k++)
        {
            values[k] = BuildPasses.Evaluate(call.Arguments[k], call.Index, lookup);
            // A float goes as its bits, read back with asfloat; a number as its whole part.
            args[k] = k < pass.Floats.Length && pass.Floats[k] ? BitConverter.SingleToUInt32Bits((float)values[k].Number) : (uint)values[k].Long;
        }

        // A library's pass sizes itself from its own parameters and constants (and a block's from its sizes), never the brick's names.
        Func<string, BuildValue?> sizes = stack;
        int at = pass.Start;
        if (pass.Library is { } library)
        {
            // Each block argument's sizes by its parameter's name (pool.n), and the first one's bare too (n).
            var given = new Dictionary<string, BuildValue>();
            BuildParameter[] blocks = [.. pass.Parameters.Where(parameter => parameter.Block is not null)];
            for (int b = blocks.Length - 1; b >= 0; b--)
                foreach ((string size, BuildValue value) in pass.Blocks[b].Sizes)
                    given[$"{blocks[b].Name}.{size}"] = given[size] = value;
            for (int k = 0; k < pass.Arguments.Length; k++)
                given[pass.Arguments[k]] = values[k];
            sizes = name => given.TryGetValue(name, out BuildValue value) ? value : library.Constant(name);
            at = call.Index;
        }

        if (pass.Pixels is not null || pass.Indirect)
            return new Run(call.Pass, 0, 0, RunValues.Of(args));
        uint over = 0, groups;
        if (pass.Over is { } elements)
        {
            over = (uint)Math.Max(0, BuildPasses.Evaluate(elements, at, sizes).Long);
            groups = (uint)((over + pass.Threads - 1) / pass.Threads);
        }
        else
            groups = (uint)Math.Max(0, BuildPasses.Evaluate(pass.Groups!, at, sizes).Long);
        return new Run(call.Pass, groups, over, RunValues.Of(args));
    }

    private void WalkLoop(BuildLoop loop, Func<string, BuildValue?> lookup, Func<string, BuildValue?> stack, Dictionary<string, BuildValue> variables,
        List<Run> runs)
    {
        bool had = variables.TryGetValue(loop.Variable, out BuildValue outer);
        variables[loop.Variable] = BuildPasses.Evaluate(loop.Start, loop.Index, lookup);
        for (int turns = 0; BuildPasses.Evaluate(loop.Test, loop.Index, lookup).IsTrue; turns++)
        {
            if (turns >= MaxIterations)
                throw new BuildProblem(loop.Index, $"this loop runs more than {MaxIterations} times.");
            Walk(loop.Body, lookup, stack, variables, runs);
            long v = variables[loop.Variable].Long;
            long by = loop.By is null ? 1 : BuildPasses.Evaluate(loop.By, loop.Index, lookup).Long;
            variables[loop.Variable] = BuildValue.Of(loop.Op switch
            {
                "++" => v + 1,
                "--" => v - 1,
                "+=" => v + by,
                "-=" => v - by,
                "*=" => v * by,
                "/=" => by == 0 ? throw new BuildProblem(loop.Index, "the loop divides by zero.") : v / by,
                "<<=" => v << (int)by,
                _ => v >> (int)by,
            });
        }

        if (had)
            variables[loop.Variable] = outer;
        else
            variables.Remove(loop.Variable);
    }

    /// <summary>A library's schedule: its uints given, then its body with only those and the library's constants in sight.</summary>
    private void WalkInline(BuildInline inline, Func<string, BuildValue?> lookup, Func<string, BuildValue?> stack, List<Run> runs)
    {
        var variables = new Dictionary<string, BuildValue>();
        for (int k = 0; k < inline.Parameters.Length; k++)
            variables[inline.Parameters[k]] = BuildPasses.Evaluate(inline.Arguments[k], inline.Index, lookup);
        BuildValue? Inside(string name) =>
            variables.TryGetValue(name, out BuildValue value) ? value : inline.Library.Constant(name);
        try
        {
            Walk(inline.Body, Inside, stack, variables, runs);
        }
        catch (BuildProblem problem) when (problem.Index != inline.Index)
        {
            throw new BuildProblem(inline.Index, $"in {inline.Name}: {problem.Message}");
        }
    }
}
