namespace Xanadu.Slang.Spine;

/// <summary>
/// The draw streams around prep (Docs/xslang/spine.md §1): prep-args empties them and sizes prep over its query, the
/// sort puts each in its order once prep has filled them and lays the quads' two end to end, so a pass draws each kind
/// of draw (quads, meshes) with one generated-draw call: the driver's fixed cost of one, about 7 µs, whatever it draws.
/// </summary>
internal static class SpineDrawStreamsCodegen
{
    /// <summary>Draw prep's args: its query over every archetype brought up to date, a thread a row.</summary>
    public static string PrepArgs(SpineQuery prep, int argsIndex, int keyWords, int meshes) => prep.Update(keyWords) + $$"""
        [shader("compute")] [numthreads(1, 1, 1)]
        void {{SpineSlangCodegen.PrepArgsEntry}}(uint3 _tid : SV_DispatchThreadID)
        {
            // The streams start empty: no quad drawn yet, each mesh pair's command at no meshlets. The ordered mesh
            // commands sit right after the opaque ones, so the mesh draws are one stream of both.
            uint* counts = _spineDrawCounts();
            counts[0] = 0u; counts[1] = 0u; counts[2] = {{2 * meshes}}u; counts[3] = 0u;
            for (uint m = 0u; m < {{meshes}}u; m++)
            {
                SpineDrawCmd empty = { m, 0u, 1u, 1u, 0u, 0u, 0u, 0u };
                _spineCmds({{SpinePlan.OpaqueMeshCommandsSlot}}u)[m] = empty;
                _spineCmds({{SpinePlan.OrderedMeshCommandsSlot}}u)[m] = empty;
            }
            uint groups = (_spineQueryUpdate{{prep.Index}}() + 63u) / 64u;
            // A target's first epoch starts with no backdrop reader seen: its prep finds the lowest one's order. A later
            // epoch draws only from the first reader on, so with none found it has nothing to prep.
            if (_spineFrame.epoch == 0u) _spineWorld()->backdropCut = 0xFFFFFFFFu;
            else if (_spineWorld()->backdropCut == 0xFFFFFFFFu) groups = 0u;
            _spineArgs()[{{argsIndex}}u] = uint4(min(groups, 65535u), groups == 0u ? 0u : 1u, 1u, 0u);
        }
        """;

    /// <summary>
    /// Sorts both streams on the GPU, a workgroup each: a bitonic sort in place over the stream padded to a power of
    /// two with sentinels. The ordered stream goes in draw order; the opaque one by pipeline, then front to back. Ties
    /// go by entity, then pipeline, so the order is the same every frame. Each workgroup then copies its stream into
    /// the one the pass draws, past the two it sorts in: the opaque draws first, the ordered after them (count 3).
    /// Before sorting, each keeps the most its stream took and the most meshlets one of its mesh commands took in the
    /// world meta (the cap gauges' draws and meshlets), uncapped, so a stream past its cap shows as more than full.
    /// </summary>
    public static string Sort(int backdropArgs, int meshes) => $$"""
        bool _spineBefore(SpineDrawCmd a, SpineDrawCmd b, bool opaque)
        {
            if (opaque)
            {
                if (a.pipeline != b.pipeline) return a.pipeline < b.pipeline;
                if (a.order != b.order) return a.order > b.order;
            }
            else if (a.order != b.order) return a.order < b.order;
            if (a.firstInstance != b.firstInstance) return a.firstInstance < b.firstInstance;
            return a.pipeline < b.pipeline;
        }

        groupshared uint _spineCut;

        [shader("compute")] [numthreads({{SpinePlan.SortThreads}}, 1, 1)]
        void {{SpineSlangCodegen.SortEntry}}(uint3 _gid : SV_GroupThreadID, uint3 _wg : SV_GroupID)
        {
        {{SpineLaps.Begin("draw sort")}}
            bool opaque = _wg.x == 1u;
            uint taken = _spineDrawCounts()[opaque ? 0u : 1u], was;
            if (_gid.x == 0u) InterlockedMax(_spineWorld()->drawPeak, taken, was);
            SpineDrawCmd* meshCmds = _spineCmds(opaque ? {{SpinePlan.OpaqueMeshCommandsSlot}}u : {{SpinePlan.OrderedMeshCommandsSlot}}u);
            for (uint m = _gid.x; m < {{meshes}}u; m += {{SpinePlan.SortThreads}}u)
                InterlockedMax(_spineWorld()->meshletPeak, meshCmds[m].vertexCount, was);
            uint n = min(taken, {{SpinePlan.MaxDraws}}u);
            SpineDrawCmd* buf = _spineCmds(opaque ? {{SpinePlan.OpaqueCommandsSlot}}u : {{SpinePlan.OrderedCommandsSlot}}u);
            uint size = 1u;
            while (size < n) size <<= 1u;
            SpineDrawCmd sentinel = { 0xFFFFFFFFu, 0u, 0u, 0u, 0xFFFFFFFFu, opaque ? 0u : 0xFFFFFFFFu, 0u, 0u };
            for (uint i = n + _gid.x; i < size; i += {{SpinePlan.SortThreads}}u)
                buf[i] = sentinel;
            DeviceMemoryBarrierWithGroupSync();
            for (uint k = 2u; k <= size; k <<= 1u)
            {
                for (uint j = k >> 1u; j > 0u; j >>= 1u)
                {
                    for (uint i = _gid.x; i < size; i += {{SpinePlan.SortThreads}}u)
                    {
                        uint l = i ^ j;
                        if (l <= i) continue;
                        SpineDrawCmd x = buf[i], y = buf[l];
                        bool rising = (i & k) == 0u;
                        if (_spineBefore(y, x, opaque) == rising) { buf[i] = y; buf[l] = x; }
                    }
                    DeviceMemoryBarrierWithGroupSync();
                }
            }

            // Epoch 0 of a target with a backdrop reader draws only what paints before the first one.
            uint cut = _spineWorld()->backdropCut;
        {{SpineBackdropCodegen.Args(backdropArgs)}}
            if (!opaque && _spineFrame.epoch == 0u && cut != 0xFFFFFFFFu)
            {
                if (_gid.x == 0u) _spineCut = n;
                GroupMemoryBarrierWithGroupSync();
                for (uint i = _gid.x; i < n; i += {{SpinePlan.SortThreads}}u)
                    if (buf[i].order >= cut && (i == 0u || buf[i - 1u].order < cut))
                        _spineCut = i;
                GroupMemoryBarrierWithGroupSync();
                n = _spineCut;
            }

            uint first = opaque ? 0u : min(_spineDrawCounts()[0], {{SpinePlan.MaxDraws}}u);
            SpineDrawCmd* drawn = _spineCmds({{SpinePlan.OpaqueCommandsSlot}}u) + {{2 * SpinePlan.MaxDraws}}u + first;
            for (uint i = _gid.x; i < n; i += {{SpinePlan.SortThreads}}u)
                drawn[i] = buf[i];
            if (!opaque && _gid.x == 0u)
                _spineDrawCounts()[3] = first + n;
        }
        """;
}
