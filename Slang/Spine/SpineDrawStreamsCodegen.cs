namespace Xanadu.Slang.Spine;

/// <summary>
/// The draw streams around prep (Docs/xslang/spine.md §1): prep-args empties them and sizes prep over its query, the
/// sort puts each in its order once prep has filled them and lays the quads' two end to end, so a pass draws each kind
/// of draw (quads, meshes) with one generated-draw call: the driver's fixed cost of one, about 7 µs, whatever it draws.
/// </summary>
internal static class SpineDrawStreamsCodegen
{
    /// <summary>
    /// What draw prep and the sort share to sort once (in the plan's header, once): past the streams, each kept (sorted) stream, then a record of
    /// eight words a stream for this pass (its hash, two words, that prep adds into), then each kept stream's key
    /// (hash, count, target, epoch, a mark). A stream's hash is the sum of every command's mix, so it doesn't hang on the
    /// order prep appends in: while it, the count and the pass match a kept stream, that stream is still its sort.
    /// </summary>
    public static string Keep => $$"""
        static const uint _spineDrawKept = 0x5350ACE1u;
        uint* _spineDrawMeta() { return (uint*)(_spineCmds({{SpinePlan.OpaqueCommandsSlot}}u) + {{4 + 2 * SpinePlan.DrawCacheSlots}}u * _spineFrame.draws); }
        SpineDrawCmd* _spineDrawCache(uint slot, uint stream) { return _spineCmds({{SpinePlan.OpaqueCommandsSlot}}u) + (4u + slot * 2u + stream) * _spineFrame.draws; }
        uint _spineDrawMix(uint x) { x ^= x >> 16u; x *= 0x7FEB352Du; x ^= x >> 15u; x *= 0x846CA68Bu; x ^= x >> 16u; return x; }
        uint _spineDrawHash(SpineDrawCmd c, uint seed)
        {
            uint h = _spineDrawMix(seed ^ c.pipeline);
            h = _spineDrawMix(h ^ c.vertexCount); h = _spineDrawMix(h ^ c.instanceCount);
            h = _spineDrawMix(h ^ c.firstInstance); return _spineDrawMix(h ^ c.order);
        }
        void _spineDrawAdd(uint stream, SpineDrawCmd c)
        {
            uint* now = _spineDrawMeta() + stream * 8u, was;
            InterlockedAdd(now[0], _spineDrawHash(c, 0x9E3779B9u), was);
            InterlockedAdd(now[1], _spineDrawHash(c, 0x85EBCA6Bu), was);
        }

        """;

    /// <summary>Draw prep's args: its query over every archetype brought up to date, a thread a row.</summary>
    public static string PrepArgs(SpineQuery prep, string argsIndex, int kindWords, int meshes) => prep.Update(kindWords) + $$"""
        [shader("compute")] [numthreads(1, 1, 1)]
        void {{SpineSlangCodegen.PrepArgsEntry}}(uint3 _tid : SV_DispatchThreadID)
        {
            // The streams start empty: no quad drawn yet, each mesh pair's command at no meshlets. The ordered mesh
            // commands sit right after the opaque ones, so the mesh draws are one stream of both.
            uint* counts = _spineDrawCounts();
            counts[0] = 0u; counts[1] = 0u; counts[2] = {{2 * meshes}}u; counts[3] = 0u;
            uint* now = _spineDrawMeta();
            now[0] = 0u; now[1] = 0u; now[8] = 0u; now[9] = 0u;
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
            _spineArgs()[{{argsIndex}}] = uint4(min(groups, 65535u), groups == 0u ? 0u : 1u, 1u, 0u);
        }
        """;

    /// <summary>
    /// Sorts both streams on the GPU, a workgroup each. The ordered stream goes in draw order; the opaque one by pipeline,
    /// then front to back. Ties go by entity, then pipeline, so the order is the same every frame. A short stream is a
    /// bitonic sort in group memory, a longer one a radix sort (<see cref="SpineDrawRadix"/>). Each workgroup then copies its
    /// stream into the one the pass draws, past the two prep fills: the opaque draws first, the ordered after them (count 3).
    /// Before sorting, each keeps the most its stream took and the most meshlets one of its mesh commands took in the
    /// world meta (the draws and meshlets gauges), past what they hold too: the host grows them by it. A mesh command
    /// past its list draws what the list holds.
    /// A stream sorts once: while it holds what it held when this pass last sorted it (<see cref="Keep"/>), the kept
    /// sort is what is drawn; else it sorts, and keeps that. A pass keeps its streams in one of
    /// <see cref="SpinePlan.DrawCacheSlots"/> slots by its target and epoch, so a frame of more passes may share one.
    /// </summary>
    public static string Sort(string backdropArgs, int meshes) => $$"""
        /// What a command sorts by, first to last: a smaller one is drawn sooner.
        uint3 _spineSortKeyOf(SpineDrawCmd c, bool opaque)
        {
            return opaque ? uint3(c.pipeline, ~c.order, c.firstInstance) : uint3(c.order, c.firstInstance, c.pipeline);
        }
        bool _spineBefore(uint3 a, uint3 b)
        {
            if (a.x != b.x) return a.x < b.x;
            if (a.y != b.y) return a.y < b.y;
            return a.z < b.z;
        }

        groupshared uint4 _spineSortKeys[{{SpinePlan.SortThreads}}];
        /// A stream of a block at most, padded to `size` with keys past any: a thread an item, each key with where its command is.
        void _spineSortBlock(SpineDrawCmd* buf, SpineDrawCmd* sorted, uint t, uint n, uint size, bool opaque)
        {
            _spineSortKeys[t] = t < n ? uint4(_spineSortKeyOf(buf[t], opaque), t) : uint4(0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, t);
            GroupMemoryBarrierWithGroupSync();
            for (uint k = 2u; k <= size; k <<= 1u)
                for (uint j = k >> 1u; j > 0u; j >>= 1u)
                {
                    uint l = t ^ j;
                    if (t < size && l > t)
                    {
                        uint4 x = _spineSortKeys[t], y = _spineSortKeys[l];
                        if (_spineBefore(y.xyz, x.xyz) == ((t & k) == 0u)) { _spineSortKeys[t] = y; _spineSortKeys[l] = x; }
                    }
                    GroupMemoryBarrierWithGroupSync();
                }
            if (t < n) sorted[t] = buf[_spineSortKeys[t].w];
        }
        {{SpineDrawRadix.Source}}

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
            {
                uint meshlets = meshCmds[m].vertexCount;
                InterlockedMax(_spineWorld()->meshletPeak, meshlets, was);
                if (meshlets > _spineFrame.meshlets) meshCmds[m].vertexCount = _spineFrame.meshlets;
            }
            uint n = min(taken, _spineFrame.draws);
            SpineDrawCmd* buf = _spineCmds(opaque ? {{SpinePlan.OpaqueCommandsSlot}}u : {{SpinePlan.OrderedCommandsSlot}}u);
            uint stream = opaque ? 0u : 1u;
            uint slot = (_spineFrame.target * 2u + _spineFrame.epoch) % {{SpinePlan.DrawCacheSlots}}u;
            uint* now = _spineDrawMeta() + stream * 8u;
            uint* kept = _spineDrawMeta() + (2u + slot * 2u + stream) * 8u;
            SpineDrawCmd* cache = _spineDrawCache(slot, stream);
            bool same = kept[0] == now[0] && kept[1] == now[1] && kept[2] == n && kept[3] == _spineFrame.target
                && kept[4] == _spineFrame.epoch && kept[5] == _spineDrawKept;
            GroupMemoryBarrierWithGroupSync();
            uint first = opaque ? 0u : min(_spineDrawCounts()[0], _spineFrame.draws);
            SpineDrawCmd* drawn = _spineCmds({{SpinePlan.OpaqueCommandsSlot}}u) + 2u * _spineFrame.draws + first;
            if (!same)
            {
                uint size = 1u;
                while (size < n) size <<= 1u;
                if (n <= {{SpinePlan.SortThreads}}u) _spineSortBlock(buf, cache, _gid.x, n, size, opaque);
                else _spineSortRadix(buf, cache, (uint2*)drawn, n, opaque);
                if (_gid.x == 0u)
                {
                    kept[0] = now[0]; kept[1] = now[1]; kept[2] = n; kept[3] = _spineFrame.target;
                    kept[4] = _spineFrame.epoch; kept[5] = _spineDrawKept;
                }
                DeviceMemoryBarrierWithGroupSync();
            }

            // Epoch 0 of a target with a backdrop reader draws only what paints before the first one.
            uint cut = _spineWorld()->backdropCut;
        {{SpineBackdropCodegen.Args(backdropArgs)}}
            if (!opaque && _spineFrame.epoch == 0u && cut != 0xFFFFFFFFu)
            {
                if (_gid.x == 0u) _spineCut = n;
                GroupMemoryBarrierWithGroupSync();
                for (uint i = _gid.x; i < n; i += {{SpinePlan.SortThreads}}u)
                    if (cache[i].order >= cut && (i == 0u || cache[i - 1u].order < cut))
                        _spineCut = i;
                GroupMemoryBarrierWithGroupSync();
                n = _spineCut;
            }

            for (uint i = _gid.x; i < n; i += {{SpinePlan.SortThreads}}u)
                drawn[i] = cache[i];
            if (!opaque && _gid.x == 0u)
                _spineDrawCounts()[3] = first + n;
        }
        """;
}
