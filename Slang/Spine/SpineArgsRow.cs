using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The indirect args of a batched system (<see cref="SpineDispatch.Batched"/>) as a row of data: a query's rows, or a
/// number known as it is compiled, a <paramref name="Group"/> of threads at a time, while its branch is taken. A hundred
/// systems are one code over a hundred rows, not a function each: playback and <c>_spine_args_all</c> both hold it.
/// </summary>
/// <param name="Slot">Where its args go.</param>
/// <param name="Count">How many rows, when it has no query.</param>
/// <param name="GateWord">The branch's word of the frame's, or -1: always.</param>
internal sealed partial record SpineArgsRow(int Slot, int Group, SpineQuery? Query, uint Count, int GateWord, uint GateValue)
{
    /// <param name="group">Its threads a group on x; 0 when it has groups on y too.</param>
    public static SpineArgsRow? Of(SpineDoll1System sys, int slot, int group, SpineQuery? query)
    {
        if (group == 0 || sys.When is not null || sys.Repeat is not null || SpineLaps.Begin("").Length > 0)
            return null;
        (int word, uint value) = (-1, 0u);
        if (sys.Gate is { } gate)
        {
            Match m = Branch().Match(gate);
            if (!m.Success)
                return null;
            (word, value) = (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), uint.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
        }

        (uint Count, int Group)? rows = sys.Domain switch
        {
            EntityDomain { Where: null } when query is { Any: null } => (0u, group),
            OnceDomain => (1u, 1),
            IndexDomain { Groups: true } idx when Number(idx.Count) is { } n => (n, 1),
            IndexDomain idx when Number(idx.Count) is { } n => (n, group),
            GroupsDomain g when Number(g.Count) is { } n => (n, 1),
            _ => null,
        };
        return rows is { } r ? new SpineArgsRow(slot, r.Group, sys.Domain is EntityDomain ? query : null, r.Count, word, value) : null;
    }

    /// <summary>The batched systems' args functions, their rows, and <c>_spineArgsAll(t)</c> working out the t-th's.</summary>
    public static string Functions(SpineIr ir, IReadOnlyList<SpineDispatch> batched, int keyWords)
    {
        var sb = new StringBuilder();
        foreach (SpineDispatch d in batched)
            sb.AppendLine(d.ArgsFunction);
        // A row a system, in their order: a frame in which the world stood runs only the first ones (SpineDispatch.Framed).
        List<SpineQuery> queries = [.. batched.Select(d => d.Row?.Query).OfType<SpineQuery>()];
        List<string> functions = [], rows = [], from = [];
        int keysAt = 0;
        foreach (SpineDispatch d in batched)
        {
            rows.Add(d.Row is { } r ? $"uint4({r.Slot}u, {r.Group}u, {(r.GateWord < 0 ? "SPINE_NONE" : $"{r.GateWord}u")}, {r.GateValue}u)" : "uint4(0u, 0u, 0u, 0u)");
            from.Add(d.Row is not { } row ? $"uint2(0u, {functions.Count}u)" : row.Query is { } q ? $"uint2({q.Index}u, {2 * keyWords * keysAt++}u)" : $"uint2(SPINE_NONE, {row.Count}u)");
            if (d.Row is null)
                functions.Add(SpineDispatch.ArgsOf(ir.Doll1Systems[d.Index].Name));
        }

        sb.AppendLine($"static const uint _spineQueryKeys[{Math.Max(1, queries.Count * 2 * keyWords)}] = {{ {(queries.Count == 0 ? "0u" : string.Join(", ", queries.Select(q => q.Keys(keyWords))))} }};");
        sb.AppendLine(SpineQuery.UpdateAny);
        // Its slot, its threads a group (0: it has a function), its branch's word and what the word is when it is taken; then its
        // query and where the query's keys are, SPINE_NONE and how many rows it has, or its function.
        sb.AppendLine($"static const uint4 _spineArgsRows[{rows.Count + 1}] = {{ {string.Concat(rows.Select(r => r + ", "))}uint4(0u, 0u, 0u, 0u) }};");
        sb.AppendLine($"static const uint2 _spineArgsFrom[{rows.Count + 1}] = {{ {string.Concat(from.Select(f => f + ", "))}uint2(0u, SPINE_NONE) }};");
        sb.AppendLine($$"""
            void _spineArgsAll(uint t)
            {
                uint4 row = _spineArgsRows[t];
                uint2 from = _spineArgsFrom[t];
                if (row.y != 0u)
                {
                    uint n = from.y;
                    if (from.x != SPINE_NONE) n = _spineQueryUpdateOf(from.x, from.y);
                    bool taken = {{(batched.Any(d => d.Row?.GateWord >= 0) ? "row.z == SPINE_NONE || _spineFrameWords[row.z] == row.w" : "true")}};
                    _spineArgs()[row.x] = taken ? uint4(min((n + row.y - 1u) / row.y, 65535u), 1u, 1u, 0u) : uint4(0u, 0u, 0u, 0u);
                    return;
                }
                switch (from.y)
                {
            """);
        for (int k = 0; k < functions.Count; k++)
            sb.AppendLine($"    case {k}u: {functions[k]}(); break;");
        return sb.AppendLine("    default: break;\n    }\n}").ToString();
    }

    private static uint? Number(string count) => uint.TryParse(count.Trim().TrimEnd('u'), NumberStyles.None, CultureInfo.InvariantCulture, out uint n) ? n : null;

    [GeneratedRegex(@"^\(*_spineFrameWords\[(\d+)u\] == (\d+)u\)*$")]
    private static partial Regex Branch();
}
