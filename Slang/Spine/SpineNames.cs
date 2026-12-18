using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>The names body lowering rewrites: inbox counts (<c>rows.count</c>) and other systems' lists (<c>system.list</c>).</summary>
internal sealed class SpineNames
{
    private readonly IReadOnlyList<SpineEventSlot> _events;

    public SpineNames(SpineSlots slots)
    {
        _events = slots.Events;
        Scenes = slots.Scene is not null;
        foreach (SpineInboxSlot inbox in slots.Inboxes)
            Inboxes.Add(inbox.Name);
        foreach (SpineListSlot list in slots.Lists)
            Lists.Add(list.Name);
        foreach (SpineRelationSlot relation in slots.Relations)
            Relations.Add(relation.Name);
    }

    public HashSet<string> Inboxes { get; } = new(StringComparer.Ordinal);

    /// <summary>Whether the plan has the scene step (so sceneSave / sceneLoad / sceneInstance lower to its helpers).</summary>
    public bool Scenes { get; }

    /// <summary>Every list by its generated name, <c>system__list</c>.</summary>
    public HashSet<string> Lists { get; } = new(StringComparer.Ordinal);

    /// <summary>The stream slot of a built-in change event consumer's domain.</summary>
    public SpineEventSlot ChangeEvent(ChangeEventDomain domain) =>
        _events.FirstOrDefault(evt => evt.Change == domain.Kind && evt.Subject == domain.Subject)
        ?? throw new XsError("spine", 0, $"no stream was made for change event {SpineChangeEvents.DisplayName(domain)}");
    /// <summary>Every relation type: <c>get/has/at/set/count/relations&lt;R&gt;</c>, <c>add R(…) to e</c>, <c>remove R[key] from e</c>.</summary>
    public HashSet<string> Relations { get; } = new(StringComparer.Ordinal);
}
