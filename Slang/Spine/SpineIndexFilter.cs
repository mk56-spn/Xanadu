using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;

namespace Xanadu.Slang.Spine;

/// <summary>A value-filtered entity system's entry (<c>where T == v</c> / <c>where T between a and b</c>).</summary>
internal static class SpineIndexFilter
{
    /// <summary>
    /// A value-filtered entity system's entry: the index's i-th entity for its key, checked for the other columns and
    /// tags the query names, then its columns loaded by pointer (or zero for an <c>out</c> column).
    /// </summary>
    internal static void Enter(StringBuilder sb, EntityDomain ed, SpineSlots slots, SpineNames names, string body)
    {
        ValueFilter filter = ed.Where!;
        SpineIndexSlot slot = SpineIndex.Slot(slots.Indexes, filter.Name)
            ?? throw new XsError("spine", 0, $"where {filter.Name}: {filter.Name}'s index isn't built");
        sb.AppendLine($"    if (_tid.x >= {SpineIndex.CountExpr(slot, filter, slots, names)}) return;");
        sb.AppendLine($"    Entity {ed.Entity} = {SpineIndex.EntityExpr(slot, filter, slots, names, "_tid.x")};");
        sb.AppendLine($"    uint _eid = {ed.Entity}.id;");
        List<string> checks = [];
        foreach (Column col in ed.Columns)
            if (col.Access != Access.Out && KindOf(slots, col.Type) is var kind and >= 0)
                checks.Add($"!_spineHasKind(_eid, {kind}u)");
        foreach (string name in ed.With)
            if (KindOf(slots, name) is var kind and >= 0)
                checks.Add($"!_spineHasKind(_eid, {kind}u)");
        if (checks.Count > 0)
            sb.AppendLine($"    if ({string.Join(" || ", checks)}) return;");
        foreach (string name in ed.Without)
            if (KindOf(slots, name) is var kind and >= 0)
                sb.AppendLine($"    if (_spineHasKind(_eid, {kind}u)) return;");
        sb.AppendLine(SpineAssertHits.Enter(body));
        foreach (Column col in ed.Columns)
        {
            if (slots.Components.FirstOrDefault(c => c.Name == col.Type) is null)
                continue;
            sb.AppendLine(col.Access == Access.Out
                ? $"    {col.Type} {col.Name} = ({col.Type})0;"
                : $"    {col.Type} {col.Name} = *_spineAt_{col.Type}({ed.Entity});");
        }
    }

    /// <summary>The kind of a component or tag named <paramref name="name"/>; -1 when the plan has none.</summary>
    private static int KindOf(SpineSlots slots, string name) =>
        slots.Components.FirstOrDefault(c => c.Name == name)?.Kind ?? slots.Tags.FirstOrDefault(t => t.Name == name)?.Kind ?? -1;

}
