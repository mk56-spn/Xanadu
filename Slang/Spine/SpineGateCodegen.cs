using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang.Compiler;
using XSlang.Frames;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A frame list's test step (Docs/xslang/frame-lists.md §8.4): once it has written its word it works out again the args
/// of every batched system right under it, so a gated system keeps one dispatch.
/// </summary>
internal static class SpineGateCodegen
{
    /// <summary><c>_spineGateArgs_…</c> for each test: the rows under it, by their places in a table, and the functions of what has no row.</summary>
    public static string Args(SpineIr ir, IReadOnlyList<SpineDispatch> batched, SpineOwners owners, SpineLink link, SpineTables tables)
    {
        var sb = new StringBuilder();
        List<string> rows = [];
        foreach (SpineDoll1System step in ir.Doll1Systems.Where(s => s.Test is not null).DistinctBy(s => s.Test))
        {
            int test = step.Test!.Value, from = rows.Count;
            List<SpineDispatch> own = [];
            foreach ((int at, SpineDispatch d) in batched.Index().Where(b => ir.Doll1Systems[b.Item.Index].GateTest == test))
                if (d.Row is null)
                    own.Add(d);
                else
                    rows.Add($"{at}u");
            bool engine = owners.IsEngine(owners.System(step.Name));
            string first = link.Uint(SpineLink.Plan, $"_spineGateFrom_{step.Name}", from, engine), end = link.Uint(SpineLink.Plan, $"_spineGateEnd_{step.Name}", rows.Count, engine);
            sb.AppendLine($"void {FrameWords.GateArgs(step.Name)}()\n{{\n    for (uint r = {first}; r < {end}; r++) _spineArgsRow(_spineGateRows()[r]);");
            foreach (SpineDispatch d in own)
                sb.AppendLine($"    {SpineDispatch.ArgsOf(ir.Doll1Systems[d.Index].Name)}();");
            sb.AppendLine("}");
        }
        tables.Add("GateRows", rows);
        return sb.ToString();
    }
}
