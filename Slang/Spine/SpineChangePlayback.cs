using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The playback snippets that raise consumed structural-change events (Docs/xslang/spine.md §9.4g): inserted into
/// <c>_spine_pb_move_at</c>, after a move has placed its row or before a delete clears its node so the old state is still
/// there. Each row is handed to its stream's emit helper keyed by the recording step's program index (<c>_spineStep</c>)
/// and the entity id, so the sort step orders a frame's changes deterministically by emitter then entity. The carry's
/// playback runs under <see cref="SpineChangeEvents.SuppressedStep"/> and raises nothing.
/// </summary>
internal static class SpineChangePlayback
{
    private static string Quiet => $"0x{SpineChangeEvents.SuppressedStep:X8}u";

    /// <summary>Raise <c>Despawned</c> for an alive entity being deleted (before its node is cleared).</summary>
    public static string DeleteEmit(SpineSlots slots)
    {
        var sb = new StringBuilder(SpineTimeline.CountDelete(slots));
        foreach (SpineEventSlot evt in slots.Events)
        {
            if (evt.Change != ChangeEventKind.Despawned)
                continue;
            sb.AppendLine($"    if (_spineStep != {Quiet}) {{ {evt.RowType} _ev = ({evt.RowType})0; _ev.entity = {{ id, _spineNodes()[id].rev }}; {SpineEvents.EmitKeyFn(evt.Identifier)}(_ev, _spineStep, id, 0u); }}");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Raise <c>Spawned</c> and the shape events (Added/Removed/TagAdded/TagRemoved) after a moved row is placed: the old
    /// archetype's key and row are still intact, so a removed component's old value is copied straight into its row.
    /// </summary>
    public static string MoveEmit(SpineSlots slots)
    {
        var sb = new StringBuilder(SpineTimeline.CountSpawn(slots));
        foreach (SpineEventSlot evt in slots.Events)
        {
            if (evt.Change is not { } change)
                continue;
            if (change == ChangeEventKind.Spawned)
            {
                sb.AppendLine($"    if (!alive && _spineStep != {Quiet}) {{ {evt.RowType} _ev = ({evt.RowType})0; _ev.entity = {{ id, _spineNodes()[id].rev }}; {SpineEvents.EmitKeyFn(evt.Identifier)}(_ev, _spineStep, id, 0u); }}");
                continue;
            }
            if (change is not (ChangeEventKind.Added or ChangeEventKind.Removed or ChangeEventKind.TagAdded or ChangeEventKind.TagRemoved)
                || evt.SubjectKind < 0)
                continue;
            int kind = evt.SubjectKind;
            int word = kind >> 5, bit = kind & 31;
            bool added = change is ChangeEventKind.Added or ChangeEventKind.TagAdded;
            string when = added ? "!had && has" : "had && !has";
            sb.AppendLine($"    {{ bool had = false; if (alive) had = ((_spineArch(old)[SPINE_A_KEY + {word}u] >> {bit}u) & 1u) != 0u; bool has = ((_spineArch(t)[SPINE_A_KEY + {word}u] >> {bit}u) & 1u) != 0u;");
            sb.Append($"    if ({when} && _spineStep != {Quiet}) {{ {evt.RowType} _ev = ({evt.RowType})0; _ev.entity = {{ id, _spineNodes()[id].rev }};");
            if (change == ChangeEventKind.Removed)
            {
                SpineComponentSlot component = slots.Components.First(c => c.Kind == kind);
                sb.Append($" _ev.old = *({component.Name}*)(_spineColumn(old, {kind}u) + uint64_t(row) * _spineStride_{component.Name});");
            }
            sb.AppendLine($" {SpineEvents.EmitKeyFn(evt.Identifier)}(_ev, _spineStep, id, 0u); }} }}");
        }
        return sb.ToString();
    }
}
