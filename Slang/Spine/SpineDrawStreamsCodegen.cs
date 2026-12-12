namespace Xanadu.Slang.Spine;

/// <summary>
/// The draw streams around prep (Docs/xslang/spine.md §1): prep-args empties them and sizes prep over its query, the
/// sort puts each in its order once prep has filled them.
/// </summary>
internal static class SpineDrawStreamsCodegen
{
    /// <summary>Draw prep's args: its query over every archetype brought up to date, a thread a row.</summary>
    public static string PrepArgs(SpineQuery prep, int argsIndex, int keyWords, int meshes) => prep.Update(keyWords) + $$"""
        [shader("compute")] [numthreads(1, 1, 1)]
        void {{SpineSlangCodegen.PrepArgsEntry}}(uint3 _tid : SV_DispatchThreadID)
        {
            // The streams start empty: no quad drawn yet, each mesh pair's command at no meshlets.
            uint* counts = _spineDrawCounts();
            counts[0] = 0u; counts[1] = 0u; counts[2] = {{meshes}}u; counts[3] = {{meshes}}u;
            for (uint m = 0u; m < {{meshes}}u; m++)
            {
                SpineDrawCmd empty = { m, 0u, 1u, 1u, 0u, 0u, 0u, 0u };
                _spineCmds({{SpinePlan.OpaqueMeshCommandsSlot}}u)[m] = empty;
                _spineCmds({{SpinePlan.OrderedMeshCommandsSlot}}u)[m] = empty;
            }
            uint groups = (_spineQueryUpdate{{prep.Index}}() + 63u) / 64u;
            // A target's first epoch starts with no backdrop reader seen: its prep finds the lowest one's order.
            if (_spineFrame.epoch == 0u) _spineWorld()->backdropCut = 0xFFFFFFFFu;
            _spineArgs()[{{argsIndex}}u] = uint4(min(groups, 65535u), groups == 0u ? 0u : 1u, 1u, 0u);
        }
        """;

    /// <summary>
    /// Sorts both streams on the GPU, a workgroup each: a bitonic sort in place over the stream padded to a power of
    /// two with sentinels (which sort last, past the count DGC runs). The ordered stream goes in draw order; the
    /// opaque one by pipeline, then front to back. Ties go by entity, then pipeline, so the order is the same every frame.
    /// </summary>
    public static string Sort() => $$"""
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

        [shader("compute")] [numthreads({{SpinePlan.SortThreads}}, 1, 1)]
        void {{SpineSlangCodegen.SortEntry}}(uint3 _gid : SV_GroupThreadID, uint3 _wg : SV_GroupID)
        {
        {{SpineLaps.Begin("draw sort")}}
            bool opaque = _wg.x == 1u;
            uint n = min(_spineDrawCounts()[opaque ? 0u : 1u], {{SpinePlan.MaxDraws}}u);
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
            if (opaque || _spineFrame.epoch != 0u || cut == 0xFFFFFFFFu)
                return;
            for (uint i = _gid.x; i < n; i += {{SpinePlan.SortThreads}}u)
                if (buf[i].order >= cut && (i == 0u || buf[i - 1u].order < cut))
                    _spineDrawCounts()[1] = i;
        }
        """;
}
