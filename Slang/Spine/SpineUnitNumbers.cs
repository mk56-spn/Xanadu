using System;
using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Gives out a plan's numbers unit by unit (Docs/xslang/spine.md §9.6): kinds, slots, ordinals and scalar offsets
/// in <see cref="SpineOwners.Ranked"/> order, so what one unit declares only moves the numbers of the units after it,
/// and the numbers go to <see cref="SpineLink"/> owned by the unit that declares them. Systems keep the order the
/// author wrote them in: that order is the plan's (<see cref="SpineOrder"/>).
/// </summary>
internal static class SpineUnitNumbers
{
    /// <summary>The program's declarations put in unit order: what <see cref="SpineSlangCodegen"/> numbers in order.</summary>
    public static SpineIr Order(SpineIr ir, SpineOwners o)
    {
        List<T> By<T>(IReadOnlyList<T> items, Func<T, int> owner) =>
            [.. items.Select((item, i) => (item, i)).OrderBy(p => o.Rank(owner(p.item))).ThenBy(p => p.i).Select(p => p.item)];
        return ir with
        {
            Components = By(ir.Components, o.Of),
            Tags = By(ir.Tags, t => o.Of(t.SourceLabel)),
            Inboxes = By(ir.Inboxes, i => o.Of(i.SourceLabel)),
            Outboxes = By(ir.Outboxes, o.Outbox),
            BufferPools = By(ir.BufferPools, b => o.Of(b.SourceLabel)),
            Events = By(ir.Events, e => o.Of(e.SourceLabel)),
            Relations = By(ir.Relations, r => o.Of(r.SourceLabel)),
            Indexes = By(ir.Indexes, o.Index),
            Uniforms = By(ir.Uniforms, u => o.Of(u.SourceLabel)),
        };
    }

    /// <summary>
    /// The slots with their device addresses' numbers given out: the engine's by name (<see cref="SpinePlaces"/>), the game's
    /// unit by unit; and the event streams (whose place is their ordinal) in unit order.
    /// </summary>
    public static SpineSlots Renumber(SpineSlots slots, SpineIr ir, SpineOwners o)
    {
        List<SpineEventSlot> events = [.. slots.Events.Select((e, i) => (e, i)).OrderBy(p => o.Rank(o.Event(p.e, ir.Events))).ThenBy(p => p.i).Select(p => p.e)];
        var engine = new List<(string Name, int Slot)>();
        var game = new List<(int Owner, int Slot)>();
        void Own(int owner, string name, params (string What, int Slot)[] numbers)
        {
            foreach ((string what, int slot) in numbers)
                if (o.IsEngine(owner))
                    engine.Add((SpineLink.Slot(what, name), slot));
                else
                    game.Add((owner, slot));
        }
        foreach ((SpineInboxSlot s, SpineInbox d) in slots.Inboxes.Zip(ir.Inboxes))
            Own(o.Of(d.SourceLabel), s.Name, ("i", s.BdaSlot));
        foreach ((SpineOutboxSlot s, SpineOutbox d) in slots.Outboxes.Zip(ir.Outboxes))
            Own(o.Outbox(d), s.Name, ("o", s.BdaSlot));
        foreach ((SpineListSlot s, SpineLocalList d) in slots.Lists.Zip(ir.Lists))
            Own(o.System(d.System), s.Name, ("l", s.BdaSlot));
        foreach ((SpineBufferSlot s, SpineBufferPool d) in slots.Buffers.Zip(ir.BufferPools))
            Own(o.Of(d.SourceLabel), s.Name, ("b", s.BdaSlot));
        foreach (SpineEventSlot e in events)
            Own(o.Event(e, ir.Events), e.Identifier, ("e", e.BdaSlot), ("eo", e.OrderBdaSlot), ("ec", e.CountBdaSlot));
        foreach (SpineRelationSlot r in slots.Relations)
            Own(o.Relation(r.Name), r.Name, ("r", r.RowsBdaSlot), ("rs", r.SpareBdaSlot), ("rw", r.WorkBdaSlot));
        foreach ((SpineIndexSlot s, SpineIndexSource d) in slots.Indexes.Zip(ir.Indexes))
            Own(o.Index(d), s.Name, ("x", s.EntriesBdaSlot), ("xv", s.ValuesBdaSlot), ("xm", s.MetaBdaSlot), ("xs", s.SortBdaSlot), ("xc", s.CountsBdaSlot));
        if (slots.SceneScratchSlot >= 0)
            Own(0, "scene", ("scratch", slots.SceneScratchSlot));

        // The engine's from the front, each where it is in every world; the game's from the back.
        Dictionary<string, int> places = SpinePlaces.Here.Of([.. engine.Select(e => e.Name)], []).Slots;
        Dictionary<int, int> map = engine.ToDictionary(e => e.Slot, e => places[e.Name]);
        int last = SpinePlaces.Slots;
        foreach ((int _, int slot) in game.Select((p, i) => (p, i)).OrderBy(q => o.Rank(q.p.Owner)).ThenBy(q => q.i).Select(q => q.p))
            map[slot] = --last;
        if (last <= map.Values.Where(at => at < last).DefaultIfEmpty(SpinePlan.FirstUserSlot).Max())
            throw new XSlang.XsError("spine", 0, $"a program reaches at most {SpinePlaces.Slots} buffers, lists and streams");
        int To(int slot) => map[slot];
        return slots with
        {
            Inboxes = [.. slots.Inboxes.Select(s => s with { BdaSlot = To(s.BdaSlot) })],
            Outboxes = [.. slots.Outboxes.Select(s => s with { BdaSlot = To(s.BdaSlot) })],
            Lists = [.. slots.Lists.Select(s => s with { BdaSlot = To(s.BdaSlot) })],
            Buffers = [.. slots.Buffers.Select(s => s with { BdaSlot = To(s.BdaSlot) })],
            Events = [.. events.Select(e => e with { BdaSlot = To(e.BdaSlot), OrderBdaSlot = To(e.OrderBdaSlot), CountBdaSlot = To(e.CountBdaSlot) })],
            Relations = [.. slots.Relations.Select(r => r with { RowsBdaSlot = To(r.RowsBdaSlot), SpareBdaSlot = To(r.SpareBdaSlot), WorkBdaSlot = To(r.WorkBdaSlot) })],
            Indexes = [.. slots.Indexes.Select(s => s with
            {
                EntriesBdaSlot = To(s.EntriesBdaSlot), ValuesBdaSlot = To(s.ValuesBdaSlot), MetaBdaSlot = To(s.MetaBdaSlot),
                SortBdaSlot = To(s.SortBdaSlot), CountsBdaSlot = To(s.CountsBdaSlot),
            })],
            SceneScratchSlot = slots.SceneScratchSlot >= 0 ? To(slots.SceneScratchSlot) : -1,
            BdaSlotCount = SpinePlaces.Slots,
        };
    }

    /// <summary>Every number the units' modules leave open, each owned by the unit that declares it.</summary>
    public static void Link(SpineLink link, SpineIr ir, SpineSlots slots, SpineOwners o)
    {
        foreach (SpineComponentSlot c in slots.Components)
            link.Uint(o.Component(c.Name), SpineLink.Component(c.Name), c.Kind);
        foreach (SpineTagBit t in slots.Tags)
            link.Uint(o.Tag(t.Name), SpineLink.Tag(t.Name), t.Kind);
        foreach (SpinePrefabSlot p in slots.Prefabs)
            link.Uint(o.Tag(p.Name), SpineLink.Tag(p.Name), p.Mark);
        foreach ((SpineInboxSlot s, SpineInbox d) in slots.Inboxes.Zip(ir.Inboxes))
            link.Same(o.Of(d.SourceLabel), SpineLink.Slot("i", s.Name), s.BdaSlot);
        foreach ((SpineOutboxSlot s, SpineOutbox d) in slots.Outboxes.Zip(ir.Outboxes))
            link.Same(o.Outbox(d), SpineLink.Slot("o", s.Name), s.BdaSlot);
        foreach ((SpineListSlot s, SpineLocalList d) in slots.Lists.Zip(ir.Lists))
            link.Same(o.System(d.System), SpineLink.Slot("l", s.Name), s.BdaSlot);
        for (int i = 0; i < slots.Buffers.Count; i++)
        {
            SpineBufferSlot s = slots.Buffers[i];
            SpineBufferPool d = ir.BufferPools[i];
            int owner = o.Of(d.SourceLabel);
            link.Same(owner, SpineLink.Slot("b", s.Name), s.BdaSlot);
            link.Same(owner, SpineLink.Cap("bn", s.Name), s.Count);
        }
        for (int i = 0; i < slots.Events.Count; i++)
        {
            SpineEventSlot e = slots.Events[i];
            int owner = o.Event(e, ir.Events);
            link.Same(owner, SpineLink.Slot("e", e.Identifier), e.BdaSlot);
            link.Same(owner, SpineLink.Slot("eo", e.Identifier), e.OrderBdaSlot);
            link.Same(owner, SpineLink.Slot("ec", e.Identifier), e.CountBdaSlot);
            link.Same(owner, SpineLink.Cap("e", e.Identifier), e.Capacity);
            if (e.IsEngine)
                link.Uint(owner, SpineEvents.Heard(e.Name), e.Consumed ? 1 : 0);
        }
        foreach (SpineRelationSlot r in slots.Relations)
        {
            int owner = o.Relation(r.Name);
            link.Uint(owner, $"_spineRelType_{r.Name}", r.Ordinal);
            link.Same(owner, SpineLink.Slot("r", r.Name), r.RowsBdaSlot);
            link.Same(owner, SpineLink.Slot("rs", r.Name), r.SpareBdaSlot);
            link.Same(owner, SpineLink.Slot("rw", r.Name), r.WorkBdaSlot);
        }
        for (int i = 0; i < slots.Indexes.Count; i++)
        {
            SpineIndexSlot s = slots.Indexes[i];
            int owner = o.Index(ir.Indexes[i]);
            link.Same(owner, SpineLink.Slot("x", s.Name), s.EntriesBdaSlot);
            link.Same(owner, SpineLink.Slot("xv", s.Name), s.ValuesBdaSlot);
            link.Same(owner, SpineLink.Slot("xm", s.Name), s.MetaBdaSlot);
            link.Same(owner, SpineLink.Slot("xs", s.Name), s.SortBdaSlot);
            link.Same(owner, SpineLink.Slot("xc", s.Name), s.CountsBdaSlot);
        }
        foreach (SpineSurfacePool pool in ir.SurfacePools)
            link.Uint(o.Of(pool.SourceLabel), $"_spineSurf_{pool.Name}", SpineAbi.PoolRange(ir, pool.Name)!.Value.First);
        foreach ((SpineUniform u, int offset) in SpineUnitHeader.Scalars(ir.Uniforms))
            link.Uint(o.Of(u.SourceLabel), $"_spineScalarAt_{u.Name}", offset);
    }

    /// <summary>The scalars' places in their block, as <see cref="SpineUnitHeader.Scalars"/> lays them out, and its size.</summary>
    public static (List<SpineScalarSlot> Scalars, int Bytes) Scalars(IReadOnlyList<SpineUniform> uniforms)
    {
        List<SpineScalarSlot> scalars = [];
        int bytes = 0;
        foreach ((SpineUniform u, int offset) in SpineUnitHeader.Scalars(uniforms))
        {
            int size = SpineUnitHeader.ScalarSize(u.Type);
            scalars.Add(new SpineScalarSlot(u.Name, u.Type, offset, size, SpineDefaults.Value(u.Attributes), SpineDefaults.Options(u.Attributes)));
            bytes = offset + ((size + 15) & ~15);
        }
        return (scalars, bytes);
    }
}
