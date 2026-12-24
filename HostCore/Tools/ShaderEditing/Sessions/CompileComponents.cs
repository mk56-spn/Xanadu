using System.Collections.Generic;
using System.Threading.Tasks;
using Friflo.Engine.ECS;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Compile the session's files at the next chance, without waiting for typing to pause: they were opened afresh, a
/// file was added or renamed, a library module saved, a value watched or a pixel inspected. <see cref="CompileSystem"/>
/// takes it off when the compile starts.
/// </summary>
internal struct CompileNow : ITag;

/// <summary>
/// The undefined-behaviour map is on (<see cref="UndefinedChecks"/>): the open file compiles with its risky calls
/// checked, each failing one a problem on its line, and its pixels painted where one went wrong. Flipping it compiles.
/// </summary>
internal struct UndefinedShown : ITag;

/// <summary>
/// The value map is on (<see cref="ValueMap"/>): the variable the caret's line sets in the open file shows on every
/// pixel, against the range the frame saw. Moving the caret to another line compiles.
/// </summary>
internal struct ValuesShown : ITag;

/// <summary>The cost map is on (<see cref="CostMap"/>): every pixel of the open file's pixel functions shows the cycles it took.</summary>
internal struct CostShown : ITag;

/// <summary>
/// The preview keeps the program it runs: a compile that finishes is said as any is, but waits
/// (<see cref="CompileState.Held"/>) until this is taken off. The running world has the edits already.
/// </summary>
internal struct HoldsProgram : ITag;

/// <summary>The session's compile: how long typing has paused, the one running off the frame, and what was last shown.</summary>
internal struct CompileState : IComponent
{
    /// <summary>The files' version the last finished compile read; -1 before one.</summary>
    public int CompiledVersion;

    /// <summary>Seconds since the code was last typed in.</summary>
    public float SinceEdit;

    /// <summary>The compile off the frame; null while none runs.</summary>
    public Task<CompileResult>? Running;

    /// <summary>How far that one is, and which version of the files it reads.</summary>
    public CompileProgress? Progress;
    public int RunningVersion;

    /// <summary>How often the version it reads was started again because nothing moved.</summary>
    public int Stalls;

    /// <summary>How often a compile that doesn't move is started again before it is given up.</summary>
    public const int Retries = 1;

    /// <summary>The last compile was given up: the same code is worth another try when it is asked for.</summary>
    public readonly bool GaveUp => Running is null && Stalls > Retries;

    /// <summary>A compile already shown whose warnings are still being looked for; null when none are.</summary>
    public CompileShown? Unlinted;

    /// <summary>The last good compile, not shown yet (<see cref="HoldsProgram"/>); null when what was compiled is shown.</summary>
    public CompileResult? Held;

    /// <summary>Something compiled since the files were opened: the preview shows the last that did.</summary>
    public bool EverCompiled;

    /// <summary>The files just opened haven't had their first compile: a spinner over the preview.</summary>
    public bool Loading;

    /// <summary>The plan's watches and the fixtures, as the preview was last given them.</summary>
    public int WatchedVersion, FixtureVersion;

    /// <summary>What the compile running is doing and for how long, once it is long enough to wonder; null otherwise.</summary>
    public readonly string? Doing => Running is null || Progress is not { } progress || progress.Taken < Wonder ? null
        : $"{progress.Doing}, {progress.Taken.TotalSeconds:0} s";

    private static readonly TimeSpan Wonder = TimeSpan.FromSeconds(0.5);

    public static CompileState Fresh => new() { CompiledVersion = -1, Loading = true };
}

/// <summary>What the bar says about the session's last compile (or what it couldn't do), in its colour.</summary>
internal struct CompileStatus(string text, Color colour) : IComponent
{
    public string Text = text;
    public Color Colour = colour;
}

/// <summary>What the session's editor hands a compile: its texts as one, where each is in it, and what reads them.</summary>
internal sealed record CompileInputs(
    int Version, string Joined, List<Placed> Places, string? Stack, List<StackFile> Files, List<StackFile> Sited,
    IEditorPreview View, HashSet<string> TypeNames, Dictionary<string, float> ShapeCosts);

/// <summary>What a compile off the frame hands back; its warnings come later than the build, which doesn't wait for them.</summary>
internal sealed record CompileResult(
    int Version, string Source, List<Placed> Places, PreviewBuild? Build, string? Error, long Ms, double SlangMs, Task<List<SlangProblem>> Lint);

/// <summary>A compile the preview was given: what went wrong, in it or in showing it, and what the preview said.</summary>
internal sealed record CompileShown(CompileResult Compiled, string? Error, string Status);
