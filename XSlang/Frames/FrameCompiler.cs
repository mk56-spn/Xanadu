using XSlang.Compiler;

namespace XSlang.Frames;

/// <summary>
/// The frame-list front end (Docs/xslang/frame-lists.md §8): a program read, checked and flattened, then lowered to the
/// <see cref="SpineIr"/> the Spine back end compiles. Engine files still in the old syntax compile beside it.
/// </summary>
public static class FrameCompiler
{
    /// <summary>What the buffer of a singleton's row is named by, before the singleton's own name.</summary>
    public const string SingletonPrefix = "_spineSingle_";

    /// <summary>What the buffer of the first values a module's singletons have had is named by (<see cref="FrameFirstValues"/>).</summary>
    public const string MadePrefix = "_spineMade_";

    /// <summary>The <c>pool Buffer</c> a singleton with fields lives in, one row: what the host asks for to read it.</summary>
    public static string SingletonBuffer(string singleton) => FrameSingletons.Buffer(singleton);

    /// <summary>The program lowered; with <paramref name="watch"/> (the IDE's builds), its loops, asserts and indexes watched (<see cref="SpineIrBuilder"/>).</summary>
    public static CompileResult CompileFrontEnd(IEnumerable<(string Label, string Text)> files, IEnumerable<(string Label, string Text)> oldSyntax, bool watch = false)
    {
        FrameProgram program = FrameProgram.Of(files);
        if (program.Problems.Count > 0)
            return CompileResult.Fail(program.Problems);
        try
        {
            return CompileResult.Ok(new FrameLowering(program).Lower(oldSyntax, watch));
        }
        catch (XsError error)
        {
            return CompileResult.Fail([error]);
        }
    }
}
