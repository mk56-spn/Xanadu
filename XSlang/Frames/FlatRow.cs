namespace XSlang.Frames;

/// <summary>
/// One place in a flattened <c>Frame</c> or <c>Start</c> (§8): a system's call or a condition's test, in the order they
/// run. <see cref="Path"/> is the call path the IDE, PERF and errors show: <c>Frame/Play/JudgePresses</c>.
/// </summary>
/// <param name="Gate">The test and branch it runs under; null when it always runs.</param>
public abstract record FlatStep(string Path, Gate? Gate, int Line);

/// <summary>A system's call: the system, and the numbers its list passes (a loop's counter already its round's value).</summary>
public sealed record FlatCall(string Path, FrameFunction System, IReadOnlyList<string> Arguments, Gate? Gate, int Line) : FlatStep(Path, Gate, Line);

/// <summary>
/// An <c>if</c>'s or <c>switch</c>'s test: worked out where it stands, after the call in it (<see cref="Result"/>) when
/// it has one (§8.5). <see cref="Counters"/> are the enclosing loops' values in this round; <see cref="List"/> is the
/// list it is written in, whose singletons it reads.
/// </summary>
public sealed record FlatTest(string Path, Condition Condition, bool Switch, FlatCall? Result, IReadOnlyDictionary<string, uint> Counters, Gate? Gate, int Line,
    FrameFunction List) : FlatStep(Path, Gate, Line)
{
    /// <summary>A switch's cases, in order: its word is the number of the one that's open, from 1.</summary>
    public IReadOnlyList<SwitchCase> Cases { get; init; } = [];
}

/// <summary>
/// A branch of a test: an <c>if</c>'s <c>true</c> or <c>false</c>, or a switch's case labels (or its <c>default</c>),
/// inside <see cref="Outer"/>'s branch when nested. <see cref="Open"/> is the test's word while it is open.
/// </summary>
public sealed record Gate(FlatTest Test, IReadOnlyList<string> Labels, bool Default, Gate? Outer, uint Open)
{
    /// <summary>How many tests deep: 1 under one <c>if</c>.</summary>
    public int Depth => 1 + (Outer?.Depth ?? 0);
}

/// <summary>A flattened list: <c>Frame</c>, or a module's <c>Start</c>, and its steps in order.</summary>
public sealed record FlatRow(FrameFunction Root, IReadOnlyList<FlatStep> Steps)
{
    public IEnumerable<FlatCall> Calls => Steps.OfType<FlatCall>();
}
