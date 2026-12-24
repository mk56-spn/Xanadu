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
    internal static void Enter(StringBuilder sb, EntityDomain ed, SpineSlots slots, SpineNames names, string body, string asks)
    {
        ValueFilter filter = ed.Where!;
        SpineIndexSlot slot = SpineIndex.Slot(slots.Indexes, filter.Name)
            ?? throw new XsError("spine", 0, $"where {filter.Name}: {filter.Name}'s index isn't built");
        sb.AppendLine($"    if (_tid.x >= {SpineIndex.CountExpr(slot, filter, slots, names)}) return;");
        sb.AppendLine($"    Entity {ed.Entity} = {SpineIndex.EntityExpr(slot, filter, slots, names, "_tid.x")};");
        sb.AppendLine($"    uint _eid = {ed.Entity}.id;");
        List<string> checks = [];
        foreach (Column col in ed.Columns)
            if (col.Access != Access.Out && SpineLink.Kind(slots, col.Type) is { } kind)
                checks.Add($"!_spineHasKind(_eid, {kind})");
        foreach (string name in ed.With)
            if (SpineLink.Kind(slots, name) is { } kind)
                checks.Add($"!_spineHasKind(_eid, {kind})");
        if (checks.Count > 0)
            sb.AppendLine($"    if ({string.Join(" || ", checks)}) return;");
        foreach (string name in ed.Without)
            if (!SpineWatchers.CanSwitch(slots, name) && SpineLink.Kind(slots, name) is { } kind)
                sb.AppendLine($"    if (_spineHasKind(_eid, {kind})) return;");
        if (asks.Length > 0)
            sb.AppendLine("    SpinePlace _at = _spinePlaceOf(_eid);").Append(asks);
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
}
