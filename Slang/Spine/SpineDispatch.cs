using System;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// How one Doll 1 system is dispatched (Docs/xslang/spine.md §8.1). A system whose groups, rounds and <c>when</c> are
/// all literal dispatches <see cref="DirectX"/> × <see cref="DirectY"/> groups for <see cref="Rounds"/> rounds. Any
/// other gets an args entry (<see cref="ArgsSuffix"/>) that runs on one GPU thread before each round and writes the
/// round's indirect dispatch into the args table at <see cref="Index"/>, 0 groups when <c>when</c> fails or the round
/// is past the GPU's count. The CPU never decides which systems a frame runs.
/// </summary>
internal sealed record SpineDispatch(
    int Index,
    int GroupSizeX,
    int GroupSizeY,
    int Rounds,
    uint DirectX,
    uint DirectY,
    string? ArgsSuffix)
{
    public static SpineDispatch Of(SpineDoll1System sys, int index, SpineNames names, SpineQuery? query, int keyWords)
    {
        (int gx, int gy) = GroupSize(sys.Domain);
        // Groups as Slang expressions; a literal when known.
        (string groupsX, string groupsY) = sys.Domain switch
        {
            OnceDomain => ("1u", "1u"),
            EntityDomain => (Ceil($"_spineQueryUpdate{query!.Index}()", gx), "1u"),
            IndexDomain { Groups: true } idx => ($"uint({SpineBodyLowerer.LowerExpression(idx.Count, names)})", "1u"),
            IndexDomain idx => (Ceil($"uint({SpineBodyLowerer.LowerExpression(idx.Count, names)})", gx), "1u"),
            GroupsDomain g => ($"uint({SpineBodyLowerer.LowerExpression(g.Count, names)})", "1u"),
            PixelDomain => (Ceil("uint(screenSize.x)", gx), Ceil("uint(screenSize.y)", gy)),
            _ => ("1u", "1u"),
        };

        int rounds = sys.Repeat?.Most ?? 1;
        bool literalRounds = sys.Repeat is null || int.TryParse(sys.Repeat.Count, out _);
        uint? directX = Literal(sys.Domain, gx);
        bool direct = directX is not null && literalRounds && sys.When is null;
        if (direct)
            return new SpineDispatch(index, gx, gy, rounds, directX!.Value, 1u, null);

        var sb = new StringBuilder();
        if (query is not null)
            sb.AppendLine(query.Update(keyWords));
        sb.AppendLine("[shader(\"compute\")] [numthreads(1, 1, 1)]");
        sb.AppendLine($"void {SpineSlangCodegen.ArgsEntry(sys.Name)}(uint3 _tid : SV_DispatchThreadID)");
        sb.AppendLine("{");
        sb.AppendLine(SpineAbi.Enter);
        sb.AppendLine(SpineLaps.Begin(sys.Name + " args"));
        if (sys.Repeat is { } rep)
            sb.AppendLine($"    uint {rep.Round} = _spineFrame.round;");
        foreach (SpineLocalList list in sys.Lists)
            sb.AppendLine($"    {list.Type}* {list.Name} = _spineList_{list.Global}();");
        sb.AppendLine($"    uint3 _g = uint3(max({groupsX}, 0u), max({groupsY}, 0u), 1u);");
        if (sys.Repeat is { } counted && !literalRounds)
            sb.AppendLine($"    if ({counted.Round} >= uint({SpineBodyLowerer.LowerExpression(counted.Count, names)})) _g = uint3(0u, 0u, 0u);");
        if (sys.When is { } when)
            sb.AppendLine($"    if (!({SpineBodyLowerer.LowerExpression(when, names)})) _g = uint3(0u, 0u, 0u);");
        sb.AppendLine("    _g.x = min(_g.x, 65535u);");
        sb.AppendLine($"    _spineArgs()[{index}u] = uint4(_g.x, _g.y, _g.z, 0u);");
        sb.AppendLine("}");
        return new SpineDispatch(index, gx, gy, rounds, 0u, 0u, sb.ToString());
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
