using System;
using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The carry pass (Docs/xslang/spine.md §12.3): when a new plan's components differ from the world it replaces, a thread
/// per old entity id reads the old world through its device address and records, into the new world's command stream,
/// that entity again (the same id and revision) with every kind both plans have by name, its fields carried over by
/// name (a field gone is dropped, a new one takes its default, one whose size changed takes its default), and its place
/// in the entity tree (inserted at the index it had). Playback then builds the new world's archetypes and tree from them
/// as from any frame's. The ids' high-water mark and free stack carry too.
/// <para>
/// A <c>DynamicMesh</c>'s <c>base</c> is a device address into a carried list, pool Buffer or some per-frame buffer; the
/// table's address map translates it to the new plan's buffer (or zeroes it when that buffer isn't carried). When the
/// world is laid out alike, the same pass runs in rebase-only mode over the copied rows.
/// </para>
/// What it needs of the old plan rides in a table of words at <see cref="SpinePlan.CarrySlot"/> (<see cref="Table"/>).
/// </summary>
public static class SpineCarryCodegen
{
    public const string Entry = "_spine_carry";

    /// <summary>The step an init runs as to leave the scalars as the CPU set them: a snapshot put back, not a new world.</summary>
    public const uint KeepScalars = 0xFFFFFFFFu;

    /// <summary>Most groups one dispatch dimension takes; ids past it run in the next row of groups.</summary>
    public const int GroupsPerRow = 65535;

    // The table's header words; a kind map of KindWords per old kind follows, then the address map (MapWords an entry).
    public const int OldWorld = 0, OldMeta = 2, OldIds = 4, OldArchWords = 5, OldKeyWords = 6, OldKinds = 7,
        OldEntities = 8, OldArchs = 10, OldPool = 12;
    public const int Mode = 13, MapOffset = 14, MapCount = 15;
    public const int OldDynKind = 16, OldDynBase = 17, OldDynCount = 18, NewDynKind = 19, NewDynBase = 20,
        NewDynCount = 21, NewDynStride = 22, NewIds = 23, OldPrefabs = 24, PrefabsAt = 25;
    public const int HeaderWords = 32, KindWords = 4, MapWords = 6;

    /// <summary>Where the old world is on the device: its buffer, its meta, its entity tables and archetype records, and the ids it holds.</summary>
    public readonly record struct From(ulong World, ulong Meta, ulong Entities, ulong Archetypes, int Ids);

    /// <summary>A buffer's address in a carry's map: its old base and size, and the new base to rebase it to.</summary>
    public readonly record struct Mapped(ulong Old, ulong Size, ulong New);

    /// <summary>
    /// The table for carrying a world laid out as <paramref name="from"/> into <paramref name="to"/>'s: its addresses and
    /// layout, then for each old kind the new kind of the same name and sort (none: dropped), its old row stride, and the
    /// field segments (old offset, new offset, bytes) to copy; then <paramref name="mapped"/>'s address map. With
    /// <paramref name="rebaseOnly"/>, the pass only rebases the new world's <c>DynamicMesh</c> bases.
    /// </summary>
    public static uint[] Table(SpinePlan from, SpinePlan to, From at,
        IReadOnlyList<Mapped>? mapped = null, bool rebaseOnly = false) =>
        Table(from.World, from.Components, from.Tags, from.Prefabs, to, at, mapped, rebaseOnly);

    /// <summary>The table for a world whose old layout is given without a whole plan (a backup loaded from disk): its layout, components, tags and prefabs, carried into <paramref name="to"/>.</summary>
    public static uint[] Table(SpineWorldLayout w, IReadOnlyList<SpineComponentSlot> fromComponents, IReadOnlyList<SpineTagBit> fromTags,
        IReadOnlyList<SpinePrefabSlot> fromPrefabs, SpinePlan to, From at, IReadOnlyList<Mapped>? mapped = null, bool rebaseOnly = false)
    {
        var words = new List<uint>(new uint[HeaderWords + KindWords * w.Kinds]);
        void Address(int word, ulong address) => (words[word], words[word + 1]) = ((uint)address, (uint)(address >> 32));
        Address(OldWorld, at.World);
        Address(OldMeta, at.Meta);
        Address(OldEntities, at.Entities);
        Address(OldArchs, at.Archetypes);
        words[OldIds] = (uint)at.Ids;
        words[OldArchWords] = (uint)w.ArchWords;
        words[OldKeyWords] = (uint)w.KeyWords;
        words[OldKinds] = (uint)w.Kinds;
        words[OldPool] = checked((uint)w.Pool);
        words[Mode] = rebaseOnly ? 1u : 0u;
        SpineComponentSlot? oldDyn = fromComponents.FirstOrDefault(c => c.Name == DynamicMesh.Name);
        SpineComponentSlot? newDyn = to.Components.FirstOrDefault(c => c.Name == DynamicMesh.Name);
        words[OldDynKind] = oldDyn is null ? uint.MaxValue : (uint)oldDyn.Kind;
        words[OldDynBase] = FieldOffset(oldDyn, "base", 0);
        words[OldDynCount] = FieldOffset(oldDyn, "count", 8);
        words[NewDynKind] = newDyn is null ? uint.MaxValue : (uint)newDyn.Kind;
        words[NewDynBase] = FieldOffset(newDyn, "base", 0);
        words[NewDynCount] = FieldOffset(newDyn, "count", 8);
        words[NewDynStride] = newDyn is null ? 0u : (uint)((newDyn.Stride + 15) & ~15);
        words[NewIds] = (uint)to.World.Ids;
        for (int k = 0; k < w.Kinds; k++)
            words[HeaderWords + KindWords * k] = uint.MaxValue;

        foreach (SpineComponentSlot c in fromComponents)
        {
            int row = HeaderWords + KindWords * c.Kind;
            if (to.Components.FirstOrDefault(n => n.Name == c.Name) is not { } next)
                continue;
            List<(int Old, int New, int Bytes)> segments = Segments(c, next);
            words[row] = (uint)next.Kind;
            words[row + 1] = (uint)((c.Stride + 15) & ~15); // a column's rows step 16-aligned (_spineStride_)
            words[row + 2] = (uint)words.Count;
            words[row + 3] = (uint)segments.Count;
            foreach ((int old, int @new, int bytes) in segments)
                words.AddRange([(uint)old, (uint)@new, (uint)bytes]);
        }
        foreach (SpineTagBit t in fromTags)
            if (to.Tags.FirstOrDefault(n => n.Name == t.Name) is { } next)
                words[HeaderWords + KindWords * t.Kind] = (uint)next.Kind;
        // Each old prefab's new number, or its nearest base's still there.
        words[OldPrefabs] = (uint)fromPrefabs.Count;
        words[PrefabsAt] = (uint)words.Count;
        Dictionary<string, int> numbers = to.Prefabs.ToDictionary(p => p.Name, p => p.Number, StringComparer.Ordinal);
        for (uint number = 1; number <= fromPrefabs.Count; number++)
            words.Add((uint)SpinePrefabSlot.Chain(fromPrefabs, number).Select(p => numbers.GetValueOrDefault(p.Name)).FirstOrDefault(n => n != 0));
        words[MapOffset] = (uint)words.Count;
        IReadOnlyList<Mapped> map = mapped ?? [];
        words[MapCount] = (uint)map.Count;
        foreach (Mapped m in map)
        {
            words.AddRange([(uint)m.Old, (uint)(m.Old >> 32), (uint)m.Size, (uint)(m.Size >> 32), (uint)m.New, (uint)(m.New >> 32)]);
        }
        return [.. words];
    }

    private static uint FieldOffset(SpineComponentSlot? slot, string field, uint fallback) =>
        slot is not null && slot.Fields.TryGetValue(field, out SpineFieldSlot at) ? (uint)at.Offset : fallback;

    /// <summary>The fields both rows hold by name and size; the whole row when neither names its fields and the sizes agree.</summary>
    private static List<(int Old, int New, int Bytes)> Segments(SpineComponentSlot from, SpineComponentSlot to)
    {
        if (from.Fields.Count == 0 || to.Fields.Count == 0)
            return from.Stride == to.Stride ? [(0, 0, from.Stride)] : [];
        return [.. from.Fields
            .Where(f => to.Fields.TryGetValue(f.Key, out SpineFieldSlot g) && g.Size == f.Value.Size && f.Value.Size % 4 == 0)
            .Select(f => (f.Value.Offset, to.Fields[f.Key].Offset, f.Value.Size))];
    }

    /// <summary>The pass, a thread an old id (rows of <see cref="GroupsPerRow"/> groups of 64), or a new id in rebase-only mode.</summary>
    public static string Source() => $$"""
        uint64_t _spineCarryMapped(uint* t, uint64_t old)
        {
            uint off = t[{{MapOffset}}], n = t[{{MapCount}}];
            for (uint e = 0u; e < n; e++)
            {
                uint* m = t + off + {{MapWords}}u * e;
                uint64_t from = uint64_t(m[0]) | (uint64_t(m[1]) << 32u);
                uint64_t size = uint64_t(m[2]) | (uint64_t(m[3]) << 32u);
                if (old >= from && old < from + size)
                    return (uint64_t(m[4]) | (uint64_t(m[5]) << 32u)) + (old - from);
            }
            return 0ull;
        }

        [shader("compute")] [numthreads(64, 1, 1)]
        void {{Entry}}(uint3 _tid : SV_DispatchThreadID)
        {
            {{SpineAbi.SlotAddr(SpinePlan.CarrySlot)}}
            uint* t = (uint*)_a;
            uint id = _tid.x + _tid.y * {{GroupsPerRow * 64}}u;
            if (t[{{Mode}}] != 0u)
            {
                uint dyn = t[{{NewDynKind}}];
                if (dyn == SPINE_NONE || id >= t[{{NewIds}}] || id >= SPINE_ENTITIES || !_spineAlive(id)) return;
                if (!_spineArchHas(_spineNodes()[id].arch, dyn)) return;
                uint64_t row = _spineRowAt(id, dyn, t[{{NewDynStride}}]);
                uint64_t oldBase = *(uint64_t*)(row + uint64_t(t[{{NewDynBase}}]));
                uint64_t newBase = _spineCarryMapped(t, oldBase);
                *(uint64_t*)(row + uint64_t(t[{{NewDynBase}}])) = newBase;
                if (newBase == 0ull) *(uint*)(row + uint64_t(t[{{NewDynCount}}])) = 0u;
                return;
            }
            if (id >= t[{{OldIds}}]) return;
            uint64_t old = uint64_t(t[{{OldWorld}}]) | (uint64_t(t[{{OldWorld + 1}}]) << 32u);
            SpineWorldMeta* om = (SpineWorldMeta*)(uint64_t(t[{{OldMeta}}]) | (uint64_t(t[{{OldMeta + 1}}]) << 32u));
            uint ids = t[{{OldIds}}];
            uint64_t entities = uint64_t(t[{{OldEntities}}]) | (uint64_t(t[{{OldEntities + 1}}]) << 32u);
            uint freeTop = min(om->freeTop, SPINE_ENTITIES);
            if (id == 0u)
            {
                _spineWorld()->sequenceId = clamp(om->sequenceId, SPINE_CPU_ENTITIES, SPINE_ENTITIES);
                _spineWorld()->freeTop = freeTop;
            }
            if (id < freeTop) _spineFreeIds()[id] = ((uint*)(entities + uint64_t({{SpineWorldLayout.NodeBytes + SpineWorldLayout.TreeRowBytes}}u * ids)))[id];

            SpineNode n = ((SpineNode*)entities)[id];
            if (id < SPINE_ENTITIES) _spineNodes()[id].rev = n.rev;
            if (n.arch == SPINE_NONE) return;
            if (id >= SPINE_ENTITIES) { _spineFail(SPINE_ERR_IDS, id + 1u); return; }
            _spineSeqStart(id);
            _spineRecord(id, SPINE_OP_CREATE, 0u, SPINE_NONE);
            // Its place in the entity tree: every child goes back in at the index it had.
            SpineTreeRow tr = ((SpineTreeRow*)(entities + uint64_t({{SpineWorldLayout.NodeBytes}}u * ids)))[id];
            if (tr.parent < SPINE_ENTITIES) _spineTreeInsert(id, tr.parent, tr.index);
            uint* a = (uint*)(uint64_t(t[{{OldArchs}}]) | (uint64_t(t[{{OldArchs + 1}}]) << 32u)) + n.arch * t[{{OldArchWords}}];
            uint prefab = a[SPINE_A_KEY + t[{{OldKeyWords}}] - 1u];
            if (prefab != 0u && prefab <= t[{{OldPrefabs}}])
            {
                uint now = t[t[{{PrefabsAt}}] + prefab - 1u];
                if (now != 0u) _spineSetPrefab(id, now);
            }
            uint64_t block = old + uint64_t(t[{{OldPool}}]) + uint64_t(a[SPINE_A_BLOCK]);
            for (uint k = 0u; k < t[{{OldKinds}}]; k++)
            {
                if (((a[SPINE_A_KEY + (k >> 5u)] >> (k & 31u)) & 1u) == 0u) continue;
                uint* m = t + {{HeaderWords}}u + {{KindWords}}u * k;
                uint nk = m[0];
                if (nk == SPINE_NONE) continue;
                if (nk >= _spineComponentKinds) { _spineRecord(id, SPINE_OP_ADD, nk, SPINE_NONE); continue; }
                uint o = _spineValueAlloc(_spineStrides()[nk]);
                if (o == SPINE_NONE) return;
                uint64_t row = _spineValuesAt() + uint64_t(o);
                _spineCpuDefault(nk, row);
                uint per = a[SPINE_A_KEY + t[{{OldKeyWords}}] + k];
                uint64_t from = block + uint64_t(a[SPINE_A_CAP]) * uint64_t(per) + uint64_t(n.row) * uint64_t(m[1]);
                for (uint s = 0u; s < m[3]; s++)
                {
                    uint* g = t + m[2] + 3u * s;
                    for (uint w = 0u; w < g[2] / 4u; w++)
                        ((uint*)(row + uint64_t(g[1])))[w] = ((uint*)(from + uint64_t(g[0])))[w];
                }
                if (k == t[{{OldDynKind}}] && nk == t[{{NewDynKind}}])
                {
                    uint64_t oldBase = *(uint64_t*)(from + uint64_t(t[{{OldDynBase}}]));
                    uint64_t newBase = _spineCarryMapped(t, oldBase);
                    *(uint64_t*)(row + uint64_t(t[{{NewDynBase}}])) = newBase;
                    if (newBase == 0ull) *(uint*)(row + uint64_t(t[{{NewDynCount}}])) = 0u;
                }
                _spineRecord(id, SPINE_OP_ADD, nk, o);
            }
        }
        """;

    /// <summary>The groups a carry of <paramref name="ids"/> old ids dispatches: x, then rows of x.</summary>
    public static (uint X, uint Y) Groups(int ids)
    {
        long groups = Math.Max(1, (ids + 63L) / 64);
        return ((uint)Math.Min(groups, GroupsPerRow), (uint)((groups + GroupsPerRow - 1) / GroupsPerRow));
    }
}
