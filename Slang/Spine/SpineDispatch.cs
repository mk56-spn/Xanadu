using System;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// How one Doll 1 system is dispatched. A system whose groups, rounds and <c>when</c> are
/// all literal dispatches <see cref="DirectX"/> × <see cref="DirectY"/> groups for <see cref="Rounds"/> rounds. Any
/// other gets an args entry (<see cref="ArgsSuffix"/>) that runs on one GPU thread before each round and writes the
/// round's indirect dispatch into the args table at <see cref="Index"/>, 0 groups when <c>when</c> fails or the round
/// is past the GPU's count. The CPU never decides which systems a frame runs.
/// A system with no counted <c>repeat</c> whose <c>when</c> and count read only what holds through a frame
/// (<see cref="SpineStatics"/>) has args that change only when the world does (its query): they are a function (<see cref="ArgsFunction"/>, <c>_spineArgsOf_NAME</c>) that <c>_spine_args_all</c>
/// runs for every such system at the frame's start, not an entry of their own, so the system costs one dispatch, not
/// two. One whose args playback changes is a row of data instead (<see cref="Row"/>), which playback goes over again.
/// </summary>
internal sealed record SpineDispatch(
    int Index,
    int GroupSizeX,
    int GroupSizeY,
    int Rounds,
    uint DirectX,
    uint DirectY,
    string? ArgsSuffix,
    string? ArgsFunction = null,
    string? ArgsOwn = null,
    bool Fusable = false,
    bool Gated = false,
    bool Framed = false,
    bool Prewritten = false)
{
    /// <summary>The query an <c>each entity</c> system runs over; its step tells the shader, so systems alike but for it share one.</summary>
    public int Query { get; init; }

    /// <summary>What its args are, when they are plain enough for a row of the table every such system shares; null when it needs its function.</summary>
    public SpineArgsRow? Row { get; init; }

    /// <summary>Its args are worked out with the world's changes (<see cref="ArgsFunction"/>), not by an entry before it.</summary>
    public bool Batched => ArgsFunction is not null;

    // Framed: a batched system whose args also read what a frame may change (its when, its count, the screen), so a
    // frame works them out again as it starts; the others hold from one playback to the next.


    public static string ArgsOf(string system) => $"_spineArgsOf_{system}";

    /// <summary>A system's own args (an args entry's work, <see cref="ArgsOwn"/>) as a function a fused run calls.</summary>
    public static string ArgsOwnOf(string system) => $"_spineArgsFn_{system}";

    /// <summary>
    /// A <see cref="Gated"/> system's <c>when</c> as a function, beside <see cref="ArgsOwn"/>: a fused run tests it before
    /// each round and skips the round outright, its args and barriers too, when it fails.
    /// </summary>
    public static string WhenOf(string system) => $"_spineWhen_{system}";

    /// <summary>
    /// Whether a fused run (SpineFusedCodegen) can call the system's body for any thread: one row a thread, every
    /// thread on its own (once, each entity, each index), with nothing shared by a workgroup.
    /// </summary>
    private static bool CanFuse(SpineDoll1System sys, int gy)
    {
        if (gy != 1 || sys.Domain is not (OnceDomain or EntityDomain or IndexDomain { Groups: false }))
            return false;
        if (sys.Domain is EntityDomain { Where: not null })
            return false;
        string body = sys.BodyText;
        string[] shared = ["groupshared", "_gid", "_wg", "GroupMemoryBarrier", "AllMemoryBarrier", "DeviceMemoryBarrier", "SV_"];
        return !Array.Exists(shared, word => body.Contains(word, StringComparison.Ordinal));
    }

    public static SpineDispatch Of(SpineDoll1System sys, int index, SpineNames names, SpineQuery? query, SpineStatics statics, SpineSlots slots)
    {
        (int gx, int gy) = GroupSize(sys.Domain);
        // Another generated step writes its indirect args: no args entry, always dispatched indirect.
        if (sys.Prewritten)
            return new SpineDispatch(index, gx, gy, 1, 0u, 0u, null, Prewritten: true);
        string Lower(string expression) => SpineBodyLowerer.LowerExpression(expression, names, slots.Components, slots.BareNames, slots.Indexes);
        // Groups as Slang expressions; a literal when known.
        (string groupsX, string groupsY) = sys.Domain switch
        {
            OnceDomain => ("1u", "1u"),
            EntityDomain ed when ed.Where is { } filter => (Ceil(SpineIndex.CountExpr(SpineIndex.Slot(slots.Indexes, filter.Name)
                ?? throw new XsError("spine", 0, $"where {filter.Name}: {filter.Name}'s index isn't built"), filter, slots, names), gx), "1u"),
            EntityDomain => (Ceil("_spineQueryUpdate(_spineQueryAt)", gx), "1u"),
            IndexDomain { Groups: true } idx => ($"uint({Lower(idx.Count)})", "1u"),
            IndexDomain idx => (Ceil($"uint({Lower(idx.Count)})", gx), "1u"),
            EventDomain evt => (Ceil($"uint({SpineEvents.CountFn(evt.Type)}())", gx), "1u"),
            ChangeEventDomain change => (Ceil($"uint({SpineEvents.CountFn(names.ChangeEvent(change).Identifier)}())", gx), "1u"),
            RelationDomain rel => (Ceil($"{SpineRelations.Count(rel.Type)}()", gx), "1u"),
            GroupsDomain g => ($"uint({Lower(g.Count)})", "1u"),
            PixelDomain => (Ceil("uint(screenSize.x)", gx), Ceil("uint(screenSize.y)", gy)),
            _ => ("1u", "1u"),
        };

        int rounds = sys.Repeat?.Most ?? 1;
        bool literalRounds = sys.Repeat is null || int.TryParse(sys.Repeat.Count, out _);
        uint? directX = Literal(sys.Domain, gx);
        bool direct = directX is not null && literalRounds && sys.When is null && sys.Gate is null;
        bool fusable = CanFuse(sys, gy);
        if (direct)
            return new SpineDispatch(index, gx, gy, rounds, directX!.Value, 1u, null, Fusable: fusable);

        SpineArgsRow? row = SpineArgsRow.Of(sys, index, groupsY == "1u" ? gx : 0, query, statics, slots, Lower);
        // Its args change only with the world (its query) or not at all through a frame. A value-filtered query's count
        // comes from the index, which the build step rewrites at the frame's start: it gets its own args entry.
        bool batched = literalRounds && (sys.When is null || statics.Holds(sys.When)) && sys.Domain switch
        {
            // A query's matches and a relation's rows change at playback, which works out rows and no functions.
            EntityDomain or RelationDomain => row is not null,
            PixelDomain => true,
            IndexDomain idx => statics.Holds(idx.Count),
            GroupsDomain g => statics.Holds(g.Count),
            // A frame list's branch: its test step works the args out again once it has written its word.
            OnceDomain => sys.Gate is not null,
            _ => false,
        };
        var sb = new StringBuilder();
        if (batched)
        {
            sb.AppendLine($"void {ArgsOf(sys.Name)}()");
            sb.AppendLine("{");
        }
        else
        {
            sb.AppendLine($"void {ArgsOwnOf(sys.Name)}()");
            sb.AppendLine("{");
        }
        sb.AppendLine(SpineLaps.Begin(sys.Name + " args"));
        string locals = Locals(sys);
        sb.Append(locals);
        sb.AppendLine($"    uint3 _g = uint3(max({groupsX}, 0u), max({groupsY}, 0u), 1u);");
        if (sys.Repeat is { } counted && !literalRounds)
            sb.AppendLine($"    if ({counted.Round} >= uint({Lower(counted.Count)})) _g = uint3(0u, 0u, 0u);");
        if (sys.When is { } when)
            sb.AppendLine($"    if (!({Lower(when)})) _g = uint3(0u, 0u, 0u);");
        if (sys.Gate is { } branch)
            sb.AppendLine($"    if (!({branch})) _g = uint3(0u, 0u, 0u);");
        sb.AppendLine("    _g.x = min(_g.x, 65535u);");
        sb.AppendLine($"    _spineArgs()[{SpineLink.Args(sys.Name)}] = uint4(_g.x, _g.y, _g.z, 0u);");
        sb.AppendLine("}");
        // A batched system's args move with the world, which playback works them out again for, unless they read what a
        // frame may change too: its when, its count, the screen.
        if (batched)
            return new SpineDispatch(index, gx, gy, rounds, 0u, 0u, null, sb.ToString(), Fusable: fusable,
                Framed: sys.Domain is not EntityDomain || sys.When is not null) { Row = row };
        if (sys.When is { } gate)
            sb.AppendLine($"bool {WhenOf(sys.Name)}()\n{{\n{locals}    return {Lower(gate)};\n}}");
        string own = sb.ToString();
        string entry = $"[shader(\"compute\")] [numthreads(1, 1, 1)]\nvoid {SpineSlangCodegen.ArgsEntry(sys.Name)}(uint3 _tid : SV_DispatchThreadID)\n{{\n{SpineAbi.Enter}\n    if (_spineHeld()) return;\n    {ArgsOwnOf(sys.Name)}();\n}}\n";
        return new SpineDispatch(index, gx, gy, rounds, 0u, 0u, own + entry, null, own, fusable, sys.When is not null);
    }

    /// <summary>The round and the system's own lists, as its args and its <c>when</c> name them.</summary>
    private static string Locals(SpineDoll1System sys)
    {
        var sb = new StringBuilder();
        if (sys.Repeat is { } rep)
            sb.AppendLine($"    uint {rep.Round} = _spineRound;");
        foreach (SpineLocalList list in sys.Lists)
            sb.AppendLine($"    {list.Type}* {list.Name} = _spineList_{list.Global}();");
        return sb.ToString();
    }

    private static string Ceil(string threads, int group) => group == 1 ? threads : $"(({threads}) + {group - 1}u) / {group}u";

    /// <summary>The domain's groups on x when they are a literal; null when the GPU decides them.</summary>
    private static uint? Literal(Domain domain, int gx) => domain switch
    {
        OnceDomain => 1u,
        IndexDomain { Groups: true } idx when uint.TryParse(idx.Count.Trim().TrimEnd('u'), out uint g) => g,
        IndexDomain idx when uint.TryParse(idx.Count.Trim().TrimEnd('u'), out uint n) => (uint)((n + gx - 1) / gx),
        GroupsDomain g when uint.TryParse(g.Count.Trim().TrimEnd('u'), out uint c) => c,
        _ => null,
    };

    public static (int X, int Y) GroupSize(Domain domain) => domain switch
    {
        OnceDomain => (1, 1),
        PixelDomain => (8, 8),
        GroupsDomain g when int.TryParse(g.GroupSize.Trim(), out int s) => (Math.Clamp(s, 1, 1024), 1),
        IndexDomain { Group: { } size } when int.TryParse(size.Trim(), out int s) => (Math.Clamp(s, 1, 1024), 1),
        _ => (64, 1),
    };
}
