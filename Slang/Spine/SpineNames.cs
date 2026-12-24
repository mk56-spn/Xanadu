using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>The names body lowering rewrites: inbox counts (<c>rows.count</c>) and other systems' lists (<c>system.list</c>).</summary>
internal sealed partial class SpineNames
{
    private readonly IReadOnlyList<SpineEventSlot> _events;

    public SpineNames(SpineSlots slots, SpineIr ir)
    {
        foreach (SpineHelper helper in ir.Helpers)
        {
            if (WordsConstant().Match(helper.Text) is { Success: true } words)
                Words.Add(words.Groups[1].Value);
            Writers.UnionWith(SpineLookups.Writers(helper.Text));
            Changers.UnionWith(SpineWatchers.Changers(helper.Text));
        }
        _events = slots.Events;
        Scenes = slots.Scene is not null;
        foreach (SpineInboxSlot inbox in slots.Inboxes)
            Inboxes.Add(inbox.Name);
        foreach (SpineListSlot list in slots.Lists)
            Lists.Add(list.Name);
        foreach (SpineRelationSlot relation in slots.Relations)
            Relations.Add(relation.Name);
        foreach (SpineBufferSlot buffer in slots.Buffers)
            if (buffer.Count == 1 && !buffer.IsList)
                SingleBuffers.Add(buffer.Name);
    }

    /// <summary>One-slot pool buffers, lowered as pointer properties so <c>name.rows</c>, <c>name.count</c> and <c>name.slot(s)</c> are lowered here.</summary>
    public HashSet<string> SingleBuffers { get; } = new(StringComparer.Ordinal);

    /// <summary>The constants the frame lists' string literals are (<c>FrameStrings</c>).</summary>
    public HashSet<string> Words { get; } = new(StringComparer.Ordinal);

    /// <summary>The helpers that may change an entity handle passed to them.</summary>
    public HashSet<string> Writers { get; } = new(StringComparer.Ordinal);

    /// <summary>The helpers that write something they are handed, of any type (<see cref="SpineWatchers.Written"/>).</summary>
    public HashSet<string> Changers { get; } = new(StringComparer.Ordinal);

    [GeneratedRegex(@"^\s*(?:public )?static const Characters (\w+) =")]
    private static partial Regex WordsConstant();

    public HashSet<string> Inboxes { get; } = new(StringComparer.Ordinal);

    /// <summary>Whether the plan has the scene step (so sceneAsk lowers to its helper).</summary>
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
