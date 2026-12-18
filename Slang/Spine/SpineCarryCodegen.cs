using System;
using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The carry pass (Docs/xslang/spine.md §12.3): when a new plan's components differ from the world it replaces, a thread
/// per old entity id reads the old world through its device address and records, into the new world's command stream,
/// that entity again (the same id and revision) with every kind both plans have by name, its fields carried over by
/// name (a field gone is dropped, a new one takes its default, one whose size changed takes its default), and its place
/// in the entity tree (inserted at the index it had). Playback then builds the new world's archetypes and tree from them
/// as from any frame's. The ids' high-water mark and free stack carry too.
/// What it needs of the old plan rides in a table of words at <see cref="SpinePlan.CarrySlot"/> (<see cref="Table"/>).
/// </summary>
public static class SpineCarryCodegen
{
    public const string Entry = "_spine_carry";

    /// <summary>The step an init runs as to leave the scalars as the CPU set them: a snapshot put back, not a new world.</summary>
    public const uint KeepScalars = 0xFFFFFFFFu;

    /// <summary>Most groups one dispatch dimension takes; ids past it run in the next row of groups.</summary>
    public const int GroupsPerRow = 65535;

    // The table's header words; a kind map of KindWords per old kind follows, then the field segments.
    private const int OldWorld = 0, OldMeta = 2, OldIds = 4, OldArchWords = 5, OldKeyWords = 6, OldKinds = 7,
        OldNodes = 8, OldFreeIds = 9, OldArchs = 10, OldPool = 11, OldTree = 12, HeaderWords = 16, KindWords = 4;

    /// <summary>
    /// The table for carrying a world laid out as <paramref name="from"/> into <paramref name="to"/>'s: its addresses and
    /// layout, then for each old kind the new kind of the same name and sort (none: dropped), its old row stride, and the
    /// field segments (old offset, new offset, bytes) to copy.
    /// </summary>
    public static uint[] Table(SpinePlan from, SpinePlan to, ulong world, ulong meta)
    {
        SpineWorldLayout w = from.World;
        var words = new List<uint>(new uint[HeaderWords + KindWords * w.Kinds]);
        words[OldWorld] = (uint)world;
        words[OldWorld + 1] = (uint)(world >> 32);
        words[OldMeta] = (uint)meta;
        words[OldMeta + 1] = (uint)(meta >> 32);
        words[OldIds] = (uint)w.Ids;
        words[OldArchWords] = (uint)w.ArchWords;
        words[OldKeyWords] = (uint)w.KeyWords;
        words[OldKinds] = (uint)w.Kinds;
        words[OldNodes] = checked((uint)w.Nodes);
        words[OldFreeIds] = checked((uint)w.FreeIds);
        words[OldArchs] = checked((uint)w.Archs);
        words[OldPool] = checked((uint)w.Pool);
        words[OldTree] = checked((uint)w.TreeRows);
        for (int k = 0; k < w.Kinds; k++)
            words[HeaderWords + KindWords * k] = uint.MaxValue;

        foreach (SpineComponentSlot c in from.Components)
        {
            int at = HeaderWords + KindWords * c.Kind;
            if (to.Components.FirstOrDefault(n => n.Name == c.Name) is not { } next)
                continue;
            List<(int Old, int New, int Bytes)> segments = Segments(c, next);
            words[at] = (uint)next.Kind;
            words[at + 1] = (uint)((c.Stride + 15) & ~15); // a column's rows step 16-aligned (_spineStride_)
            words[at + 2] = (uint)words.Count;
            words[at + 3] = (uint)segments.Count;
            foreach ((int old, int @new, int bytes) in segments)
                words.AddRange([(uint)old, (uint)@new, (uint)bytes]);
        }
        foreach (SpineTagBit t in from.Tags)
            if (to.Tags.FirstOrDefault(n => n.Name == t.Name) is { } next)
                words[HeaderWords + KindWords * t.Kind] = (uint)next.Kind;
        return [.. words];
    }

    /// <summary>The fields both rows hold by name and size; the whole row when neither names its fields and the sizes agree.</summary>
    private static List<(int Old, int New, int Bytes)> Segments(SpineComponentSlot from, SpineComponentSlot to)
    {
        if (from.Fields.Count == 0 || to.Fields.Count == 0)
            return from.Stride == to.Stride ? [(0, 0, from.Stride)] : [];
        return [.. from.Fields
            .Where(f => to.Fields.TryGetValue(f.Key, out SpineFieldSlot g) && g.Size == f.Value.Size && f.Value.Size % 4 == 0)
            .Select(f => (f.Value.Offset, to.Fields[f.Key].Offset, f.Value.Size))];
    }

    /// <summary>The pass, a thread an old id (rows of <see cref="GroupsPerRow"/> groups of 64).</summary>
    public static string Source() => $$"""
        [shader("compute")] [numthreads(64, 1, 1)]
        void {{Entry}}(uint3 _tid : SV_DispatchThreadID)
        {
            {{SpineAbi.SlotAddr(SpinePlan.CarrySlot)}}
            uint* t = (uint*)_a;
            uint id = _tid.x + _tid.y * {{GroupsPerRow * 64}}u;
            if (id >= t[{{OldIds}}]) return;
            uint64_t old = uint64_t(t[{{OldWorld}}]) | (uint64_t(t[{{OldWorld + 1}}]) << 32u);
            SpineWorldMeta* om = (SpineWorldMeta*)(uint64_t(t[{{OldMeta}}]) | (uint64_t(t[{{OldMeta + 1}}]) << 32u));
            uint freeTop = min(om->freeTop, SPINE_ENTITIES);
            if (id == 0u)
            {
                _spineWorld()->sequenceId = clamp(om->sequenceId, SPINE_CPU_ENTITIES, SPINE_ENTITIES);
                _spineWorld()->freeTop = freeTop;
            }
            if (id < freeTop) _spineFreeIds()[id] = ((uint*)(old + uint64_t(t[{{OldFreeIds}}])))[id];

            SpineNode n = ((SpineNode*)(old + uint64_t(t[{{OldNodes}}])))[id];
            if (id < SPINE_ENTITIES) _spineNodes()[id].rev = n.rev;
            if (n.arch == SPINE_NONE) return;
            if (id >= SPINE_ENTITIES) { _spineFail(SPINE_ERR_IDS, id + 1u); return; }
            _spineSeqStart(id);
            _spineRecord(id, SPINE_OP_CREATE, 0u, SPINE_NONE);
            // Its place in the entity tree: every child goes back in at the index it had.
            SpineTreeRow tr = ((SpineTreeRow*)(old + uint64_t(t[{{OldTree}}])))[id];
            if (tr.parent < SPINE_ENTITIES) _spineTreeInsert(id, tr.parent, tr.index);
            uint* a = (uint*)(old + uint64_t(t[{{OldArchs}}])) + n.arch * t[{{OldArchWords}}];
            uint64_t block = old + uint64_t(t[{{OldPool}}]) + uint64_t(a[SPINE_A_BLOCK]);
            for (uint k = 0u; k < t[{{OldKinds}}]; k++)
            {
                if (((a[SPINE_A_KEY + (k >> 5u)] >> (k & 31u)) & 1u) == 0u) continue;
                uint* m = t + {{HeaderWords}}u + {{KindWords}}u * k;
                uint nk = m[0];
                if (nk == SPINE_NONE) continue;
                if (nk >= _spineComponentKinds) { _spineRecord(id, SPINE_OP_ADD, nk, SPINE_NONE); continue; }
                uint o = _spineValueAlloc(_spineStrides[nk]);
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
