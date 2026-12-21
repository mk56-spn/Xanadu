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
    /// The slots with their device addresses' numbers given out unit by unit (the tools' last), and the event streams
    /// (whose place is their ordinal) in unit order.
    /// </summary>
    public static SpineSlots Renumber(SpineSlots slots, SpineIr ir, SpineOwners o)
    {
        List<SpineEventSlot> events = [.. slots.Events.Select((e, i) => (e, i)).OrderBy(p => o.Rank(o.Event(p.e, ir.Events))).ThenBy(p => p.i).Select(p => p.e)];
        var owned = new List<(int Owner, int Slot)>();
        void Own(int owner, params int[] numbers) { foreach (int n in numbers) owned.Add((owner, n)); }
        foreach ((SpineInboxSlot s, SpineInbox d) in slots.Inboxes.Zip(ir.Inboxes))
            Own(o.Of(d.SourceLabel), s.BdaSlot);
        foreach ((SpineOutboxSlot s, SpineOutbox d) in slots.Outboxes.Zip(ir.Outboxes))
            Own(o.Outbox(d), s.BdaSlot);
        foreach ((SpineListSlot s, SpineLocalList d) in slots.Lists.Zip(ir.Lists))
            Own(o.System(d.System), s.BdaSlot);
        foreach ((SpineBufferSlot s, SpineBufferPool d) in slots.Buffers.Zip(ir.BufferPools))
            Own(o.Of(d.SourceLabel), s.BdaSlot);
        foreach (SpineEventSlot e in events)
            Own(o.Event(e, ir.Events), e.BdaSlot, e.OrderBdaSlot, e.CountBdaSlot);
        foreach (SpineRelationSlot r in slots.Relations)
            Own(o.Relation(r.Name), r.RowsBdaSlot, r.SpareBdaSlot, r.WorkBdaSlot);
        foreach ((SpineIndexSlot s, SpineIndexSource d) in slots.Indexes.Zip(ir.Indexes))
            Own(o.Index(d), s.EntriesBdaSlot, s.ValuesBdaSlot, s.MetaBdaSlot, s.SortBdaSlot, s.CountsBdaSlot);
        if (slots.SceneScratchSlot >= 0)
            Own(0, slots.SceneScratchSlot);

        var map = new Dictionary<int, int>();
        int next = SpinePlan.FirstUserSlot;
        foreach ((int _, int slot) in owned.Select((p, i) => (p, i)).OrderBy(q => o.Rank(q.p.Owner)).ThenBy(q => q.i).Select(q => q.p))
            map[slot] = next++;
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
        };
    }

    /// <summary>Every number the units' modules leave open, each owned by the unit that declares it.</summary>
    public static void Link(SpineLink link, SpineIr ir, SpineSlots slots, SpineOwners o)
    {
        foreach (SpineComponentSlot c in slots.Components)
            link.Uint(o.Component(c.Name), $"_spineCompBit_{c.Name}", c.Kind);
        foreach (SpineTagBit t in slots.Tags)
            link.Uint(o.Tag(t.Name), $"_spineTagBit_{t.Name}", t.Kind);
        foreach ((SpineInboxSlot s, SpineInbox d) in slots.Inboxes.Zip(ir.Inboxes))
        {
            link.Uint(o.Of(d.SourceLabel), SpineLink.Slot("i", s.Name), s.BdaSlot);
            link.Uint(o.Of(d.SourceLabel), SpineLink.Ordinal("i", s.Name), s.CountIndex);
        }
        foreach ((SpineOutboxSlot s, SpineOutbox d) in slots.Outboxes.Zip(ir.Outboxes))
            link.Uint(o.Outbox(d), SpineLink.Slot("o", s.Name), s.BdaSlot);
        foreach ((SpineListSlot s, SpineLocalList d) in slots.Lists.Zip(ir.Lists))
            link.Uint(o.System(d.System), SpineLink.Slot("l", s.Name), s.BdaSlot);
        for (int i = 0; i < slots.Buffers.Count; i++)
        {
            SpineBufferSlot s = slots.Buffers[i];
            SpineBufferPool d = ir.BufferPools[i];
            int owner = o.Of(d.SourceLabel);
            link.Uint(owner, SpineLink.Slot("b", s.Name), s.BdaSlot);
            link.Uint(owner, SpineLink.Cap("bn", s.Name), s.Count);
            link.Uint(owner, SpineLink.Ordinal("b", s.Name), i);
            link.Uint(owner, SpineLink.Ordinal("bc", s.Name), slots.Inboxes.Count + i);
        }
        for (int i = 0; i < slots.Events.Count; i++)
        {
            SpineEventSlot e = slots.Events[i];
            int owner = o.Event(e, ir.Events);
            link.Uint(owner, SpineLink.Slot("e", e.Identifier), e.BdaSlot);
            link.Uint(owner, SpineLink.Slot("eo", e.Identifier), e.OrderBdaSlot);
            link.Uint(owner, SpineLink.Slot("ec", e.Identifier), e.CountBdaSlot);
            link.Uint(owner, SpineLink.Cap("e", e.Identifier), e.Capacity);
            link.Uint(owner, SpineLink.Ordinal("e", e.Identifier), i);
        }
        foreach (SpineRelationSlot r in slots.Relations)
        {
            int owner = o.Relation(r.Name);
            link.Uint(owner, $"_spineRelType_{r.Name}", r.Ordinal);
            link.Uint(owner, SpineLink.Slot("r", r.Name), r.RowsBdaSlot);
            link.Uint(owner, SpineLink.Slot("rs", r.Name), r.SpareBdaSlot);
            link.Uint(owner, SpineLink.Slot("rw", r.Name), r.WorkBdaSlot);
            link.Uint(owner, SpineLink.Cap("r", r.Name), r.Capacity);
            link.Uint(owner, SpineLink.Cap("rsort", r.Name), r.SortSize);
        }
        for (int i = 0; i < slots.Indexes.Count; i++)
        {
            SpineIndexSlot s = slots.Indexes[i];
            int owner = o.Index(ir.Indexes[i]);
            link.Uint(owner, SpineLink.Slot("x", s.Name), s.EntriesBdaSlot);
            link.Uint(owner, SpineLink.Slot("xv", s.Name), s.ValuesBdaSlot);
            link.Uint(owner, SpineLink.Slot("xm", s.Name), s.MetaBdaSlot);
            link.Uint(owner, SpineLink.Slot("xs", s.Name), s.SortBdaSlot);
            link.Uint(owner, SpineLink.Slot("xc", s.Name), s.CountsBdaSlot);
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
