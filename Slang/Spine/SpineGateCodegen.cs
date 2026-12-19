using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A frame list's test step (Docs/xslang/frame-lists.md §8.4): once it has written its word it works out again the args
/// of every batched system whose innermost test it is, so a gated system keeps one dispatch. A system under a deeper
/// test is that test's: the deeper test's step always runs between this one and the system.
/// </summary>
internal static class SpineGateCodegen
{
    /// <summary><c>_spineGateArgs_k</c> for test <paramref name="test"/>, and the args functions it calls (each system's in one entry only).</summary>
    public static string Args(SpineIr ir, IReadOnlyList<SpineDispatch> dispatches, int test)
    {
        var sb = new System.Text.StringBuilder();
        List<SpineDispatch> under = [.. dispatches.Where(d => d.Batched && ir.Doll1Systems[d.Index].GateTests is [.., var innermost] && innermost == test)];
        foreach (SpineDispatch d in under)
            sb.AppendLine(d.ArgsFunction);
        sb.AppendLine($"void _spineGateArgs_{test}()\n{{");
        foreach (SpineDispatch d in under)
            sb.AppendLine($"    {SpineDispatch.ArgsOf(ir.Doll1Systems[d.Index].Name)}();");
        sb.AppendLine("}");
        return sb.ToString();
    }
}
