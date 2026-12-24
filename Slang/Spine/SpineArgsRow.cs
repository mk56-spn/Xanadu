using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using XSlang;
using XSlang.Compiler;
using XSlang.Frames;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The indirect args of a batched system (<see cref="SpineDispatch.Batched"/>) as a row of data (<see cref="SpineTables"/>):
/// a query's rows, a relation's, or a number that holds from one world to the next, a <paramref name="Group"/> of threads
/// at a time, while its branch is taken. Playback and <c>_spine_args_all</c> hold one code for them all. All that
/// playback changes is a row; what else a frame may change has a function (<see cref="SpineDispatch.ArgsFunction"/>).
/// </summary>
/// <param name="Slot">Where its args go.</param>
/// <param name="From">Its query's number, or <see cref="Counted"/> or <see cref="Relation"/>.</param>
/// <param name="Count">How many rows, when it is counted; the relation's rows' slot.</param>
/// <param name="Gate">Its branch's word of the frame's, and what it is while the branch is taken; null when it always runs.</param>
internal sealed partial record SpineArgsRow(int Slot, int Group, string From, string Count, (string Word, string Open)? Gate)
{
    private const string Counted = "0xFFFFFFFFu", Relation = "0xFFFFFFFEu";

    /// <param name="group">Its threads a group on x; 0 when it has groups on y too.</param>
    public static SpineArgsRow? Of(SpineDoll1System sys, int slot, int group, SpineQuery? query, SpineStatics statics, SpineSlots slots, Func<string, string> lower)
    {
        if (group == 0 || sys.When is not null)
            return null;
        (string, string)? gate = null;
        if (sys.Gate is { } open)
        {
            if (Branch().Match(open) is not { Success: true } m)
                return null;
            gate = (m.Groups[1].Value, m.Groups[2].Value);
        }

        (string From, string Count, int Group)? rows = sys.Domain switch
        {
            EntityDomain { Where: null } when query is not null => ($"{query.Index}u", "0u", group),
            RelationDomain rel when slots.Relations.FirstOrDefault(r => r.Name == rel.Type) is { } r => (Relation, $"{r.RowsBdaSlot}u", group),
            OnceDomain => (Counted, "1u", 1),
            IndexDomain idx when statics.Fixed(idx.Count) => (Counted, $"uint({lower(idx.Count)})", idx.Groups ? 1 : group),
            GroupsDomain g when statics.Fixed(g.Count) => (Counted, $"uint({lower(g.Count)})", 1),
            _ => null,
        };
        return rows is { } row ? new SpineArgsRow(slot, row.Group, row.From, row.Count, gate) : null;
    }

    /// <summary>The batched systems' rows, in their order: a frame in which the world stood runs only the first ones (<see cref="SpineDispatch.Framed"/>).</summary>
    public static void Tables(SpineIr ir, IReadOnlyList<SpineDispatch> batched, SpineSlots slots, SpineTables tables)
    {
        List<string> rows = [], from = [];
        int functions = 0;
        foreach (SpineDispatch d in batched)
        {
            rows.AddRange(d.Row is { } r ? [$"{r.Slot}u", $"{r.Group}u", r.Gate is { } g ? $"{ir.FrameNumbers.First(n => n.Name == g.Word).Value + 1u}u" : "0u", r.Gate?.Open ?? "0u"] : ["0u", "0u", "0u", "0u"]);
            from.AddRange(d.Row is { } row ? [row.From, row.Count] : ["0u", $"{functions++}u"]);
        }

        // Its slot, its threads a group (0: it has a function), its branch's word (from 1; 0: always open) and what opens it; what its count is of, and the count.
        tables.Add("ArgsRows", rows, 4);
        tables.Add("ArgsFrom", from, 2);
        tables.Number("_spineArgsCount", batched.Count);
        // The frame's words are a buffer of the program's own when it has a test: a program without one has no branches to read them for.
        tables.Number("_spineArgsWords", slots.Buffers.FirstOrDefault(b => b.Name == FrameWords.Buffer)?.BdaSlot ?? 0);
    }

    /// <summary><c>_spineArgsRow(t)</c>, which works the t-th system's args out by its row and says whether it has one.</summary>
    public static string Source => $$"""
        bool _spineArgsRow(uint t)
        {
            uint4 row = _spineArgsRows()[t];
            uint2 from = _spineArgsFrom()[t];
            if (row.y == 0u) return false;
            uint n = from.y;
            if (from.x == {{Relation}}) { {{SpineAbi.SlotAt("from.y")}} n = ((uint*)_a)[0]; }
            else if (from.x != {{Counted}}) n = _spineQueryUpdate(from.x);
            bool taken = row.z == 0u;
            if (!taken) { {{SpineAbi.SlotAt("_spineArgsWords")}} taken = ((uint*)_a)[row.z - 1u] == row.w; }
            _spineArgs()[row.x] = taken ? uint4(min((n + row.y - 1u) / row.y, 65535u), 1u, 1u, 0u) : uint4(0u, 0u, 0u, 0u);
            return true;
        }

        """;

    /// <summary>The functions of the batched systems without a row, and <c>_spineArgsAll(t)</c> working out the t-th's args whichever it has.</summary>
    public static string Functions(SpineIr ir, IReadOnlyList<SpineDispatch> batched)
    {
        var sb = new StringBuilder();
        List<SpineDispatch> own = [.. batched.Where(d => d.Row is null)];
        foreach (SpineDispatch d in own)
            sb.AppendLine(d.ArgsFunction);
        sb.AppendLine("void _spineArgsAll(uint t)\n{\n    if (_spineArgsRow(t)) return;\n    switch (_spineArgsFrom()[t].y)\n    {");
        for (int k = 0; k < own.Count; k++)
            sb.AppendLine($"    case {k}u: {SpineDispatch.ArgsOf(ir.Doll1Systems[own[k].Index].Name)}(); break;");
        return sb.AppendLine("    default: break;\n    }\n}").ToString();
    }

    [GeneratedRegex(@"^\(_spineFrameWords\[(\w+)\] == (\d+u)\)$")]
    private static partial Regex Branch();
}
