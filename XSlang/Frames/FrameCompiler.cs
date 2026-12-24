using XSlang.Compiler;

namespace XSlang.Frames;

/// <summary>
/// The frame-list front end (Docs/xslang/frame-lists.md §8): a program read, checked and flattened, then lowered to the
/// <see cref="SpineIr"/> the Spine back end compiles. The engine's own steps (<c>SpineCpuComponents</c>), written as systems, compile beside it.
/// </summary>
public static class FrameCompiler
{
    /// <summary>What the buffer of a singleton's row is named by, before the singleton's own name.</summary>
    public const string SingletonPrefix = "_spineSingle_";

    /// <summary>What the buffer of the first values a module's singletons have had is named by (<see cref="FrameFirstValues"/>).</summary>
    public const string MadePrefix = "_spineMade_";

    /// <summary>
    /// What the singletons that are entities are made of, as one statement: <c>_spineFirstParts(made) { spawn row; add X(…) to it; add Tag to it; … }</c>,
    /// whose spawns and adds what reads bodies for their effects sees as it does any other.
    /// The first words of <c>made</c> are its rows', in order; the back end makes a table of it (SpineFirstParts).
    /// </summary>
    public const string FirstParts = "_spineFirstParts";

    /// <summary>The <c>pool Buffer</c> a singleton with fields lives in, one row: what the host asks for to read it.</summary>
    public static string SingletonBuffer(string singleton) => FrameSingletons.Buffer(singleton);

    /// <summary>The program lowered; with <paramref name="watch"/> (the IDE's builds), its loops, asserts and indexes watched (<see cref="SpineIrBuilder"/>).</summary>
    public static CompileResult CompileFrontEnd(IEnumerable<(string Label, string Text)> files, IEnumerable<(string Label, string Text)> ownSystems, bool watch = false)
    {
        var reactionProblems = new List<XsError>();
        var written = new List<(string Label, string Text)>();
        foreach ((string Label, string Text) f in files)
        {
            (string reacted, List<XsError> probs) = SceneReactions.LowerFile(f.Label, f.Text);
            reactionProblems.AddRange(probs);
            written.Add((f.Label, SceneBlocks.Lowered(f.Label, reacted)));
        }
        if (reactionProblems.Count > 0)
            return CompileResult.Fail(reactionProblems);
        // Before the states: which actions are listened to is asked of them, below their change.
        written = ActionWriter.With(written, reactionProblems);
        if (reactionProblems.Count > 0)
            return CompileResult.Fail(reactionProblems);
        written = FrameStates.With(written, reactionProblems);
        if (reactionProblems.Count > 0)
            return CompileResult.Fail(reactionProblems);
        written = MotionWriter.With(written, reactionProblems);
        if (reactionProblems.Count > 0)
            return CompileResult.Fail(reactionProblems);
        written = [.. FrameClock.With(written)];
        FrameProgram program = FrameProgram.Of(written);
        // Delayed events add to their modules' texts, so the program is read again with them.
        if (FrameDelayed.Added(program, written) is { } delayed)
            program = FrameProgram.Of(written = delayed);
        (List<(string Label, string Text)>? withEffects, List<XsError> effectProblems) = RichEffects.Added(program, written);
        if (effectProblems.Count > 0)
            return CompileResult.Fail(effectProblems);
        if (withEffects is not null)
            program = FrameProgram.Of(written = withEffects);
        if (program.Problems.Count > 0)
            return CompileResult.Fail(program.Problems);
        (List<(string Label, string Text)> apart, IReadOnlyDictionary<string, PackageNameRef> names) = FrameNames.Apart(program, written);
        if (names.Count > 0)
            program = FrameProgram.Of(apart);
        if (program.Problems.Count > 0)
            return CompileResult.Fail(program.Problems.Select(p => new XsError(p.Label, p.Line, PackageRewrite.Demangle(p.Problem, names))));
        try
        {
            var warnings = names.Count == 0
                ? program.Warnings
                : [.. program.Warnings.Select(w => new XsError(w.Label, w.Line, PackageRewrite.Demangle(w.Problem, names)))];
            return CompileResult.Ok(new FrameLowering(program, names).Lower(ownSystems, watch) with { Names = names }) with { Warnings = warnings };
        }
        catch (XsError error)
        {
            return CompileResult.Fail([new XsError(error.Label, error.Line, PackageRewrite.Demangle(error.Problem, names))]);
        }
    }
}
