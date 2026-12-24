namespace XSlang.Compiler;

/// <summary>Doll 1 compute system: sim, UI layout/input, 3D transforms/culling, dynamic mesh deform, pixel ops.</summary>
public sealed record SpineDoll1System(
    string Name,
    bool IsPublic,
    Domain Domain,
    IReadOnlyList<string> After,
    IReadOnlyList<string> Reads,
    IReadOnlyList<string> Writes,
    SpineRepeat? Repeat,
    string? When,
    string? LaunchedBy,
    string BodyText,
    IReadOnlyList<Statement> Statements,
    IReadOnlyList<SpineLocalList> Lists,
    int Line,
    string SourceLabel,
    int BodyLine = 0)
{
    /// <summary>Its indirect dispatch is written into the args table by another generated step, not an args entry of its own.</summary>
    public bool Prewritten { get; init; }

    /// <summary>
    /// A frame list's branch it runs under (Docs/xslang/frame-lists.md §8.4), as a Slang bool over the frame's gate words;
    /// null when it always runs. Its args give 0 groups when it is false, and it keeps a batched system batched: the
    /// test steps of <see cref="GateTests"/> work its args out again once they have written their words.
    /// </summary>
    public string? Gate { get; init; }

    /// <summary>The tests whose words <see cref="Gate"/> reads, outermost first.</summary>
    public IReadOnlyList<int> GateTests { get; init; } = [];

    /// <summary>Set for a step that runs only as a world begins (§7).</summary>
    public SpineStart? Start { get; init; }

    /// <summary>
    /// A frame list's test step: it writes gate word <see cref="Test"/>, then works out again the args of every batched
    /// system whose <see cref="GateTests"/> hold it (<c>_spineGateArgs_k</c>, emitted into its entry). Null for any other.
    /// </summary>
    public int? Test { get; init; }

    /// <summary>
    /// The round its first one runs as (<c>_spineRound</c>): how a frame list's call hands over the number it passes, so
    /// that a <c>for</c>'s calls, alike but for it, share one shader.
    /// </summary>
    public uint FirstRound { get; init; }

    /// <summary>Whether it is of a <c>FixedStep</c> (Docs/xslang/frame-lists.md §7.1): the runner goes round all such steps once for each step it records.</summary>
    public bool InStep { get; init; }

    /// <summary>A frame list's call path (e.g. <c>Frame/UpdatePlay/JudgePresses</c>, <c>Frame/if@12</c>); null for old-syntax systems.</summary>
    public string? Path { get; init; }

    /// <summary>The number of a system that runs over what was written since it last ran (§7.9), and the components it watches; null for any other.</summary>
    public int? Watcher { get; init; }
    public IReadOnlyList<string> Watches { get; init; } = [];

    /// <summary>The events it reads without running over them: an entity's (Docs/xslang/frame-lists.md §5.1).</summary>
    public IReadOnlyList<string> EventsRead { get; init; } = [];

    /// <summary>The events the helpers it calls send: its body doesn't say them.</summary>
    public IReadOnlyList<string> EventsSent { get; init; } = [];

    /// <summary>Whether it reads an event's stream, so runs after its last sender and its sort.</summary>
    public bool Consumes(string e) => Domain is EventDomain domain && domain.Type == e || EventsRead.Contains(e);
}
