using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The tree part of a scene load (<see cref="SpineScene"/>), between its spawns and its components, so an entity has its
/// parent before anything reacts to what it wears. The links are sorted by parent, place among its siblings and local id
/// (skipped when the file is in that order already), then recorded in batches in that order: a child's index is its rank in
/// its parent's run, so siblings keep their order however many frames the batches take and whatever gaps the save left.
/// An instance's roots go after the children its parent has.
/// </summary>
internal static class SpineSceneLink
{
    public static void Emit(StringBuilder sb) => sb.AppendLine("""
        // A link: (parent's local id, place, its own local index), after the map.
        bool _spineSceneLinkBefore(uint* a, uint* b)
        {
            if (a[0] != b[0]) return a[0] < b[0];
            if (a[1] != b[1]) return a[1] < b[1];
            return a[2] < b[2];
        }
        void _spineSceneLinkSwap(uint* links, uint i, uint l)
        {
            uint* a = links + 3u * i;
            uint* b = links + 3u * l;
            if (!_spineSceneLinkBefore(b, a)) return;
            for (uint w = 0u; w < 3u; w++) { uint v = a[w]; a[w] = b[w]; b[w] = v; }
        }
        // A bitonic sort whose every step leaves the smaller first, so ranks past n need no padding.
        void _spineSceneLinkSort(uint t, uint* links, uint n)
        {
            for (uint size = 2u; size < 2u * n; size <<= 1u)
            {
                for (uint i = t; i < n; i += SC_THREADS)
                {
                    uint l = i ^ (size - 1u);
                    if (l > i && l < n) _spineSceneLinkSwap(links, i, l);
                }
                DeviceMemoryBarrierWithGroupSync();
                for (uint j = size >> 2u; j > 0u; j >>= 1u)
                {
                    for (uint i = t; i < n; i += SC_THREADS)
                    {
                        uint l = i ^ j;
                        if (l > i && l < n) _spineSceneLinkSwap(links, i, l);
                    }
                    DeviceMemoryBarrierWithGroupSync();
                }
            }
        }
        /// The first link whose parent is at least `parent`.
        uint _spineSceneLinkRun(uint* links, uint n, uint parent)
        {
            uint lo = 0u, hi = n;
            while (lo < hi)
            {
                uint mid = (lo + hi) >> 1u;
                if (links[3u * mid] < parent) lo = mid + 1u; else hi = mid;
            }
            return lo;
        }
        void _spineSceneLinkBatch(uint t)
        {
            uint* st = _spineSceneScratch();
            uint* p = st + SC_SCRATCH_BASE;
            uint ec = st[SC_ST_EC], parent = st[SC_ST_PARENT];
            bool hangs = st[SC_ST_OP] == SC_OP_INSTANCE && parent != 0u && _spineAlive(parent);
            uint* map = st + st[SC_ST_MAP];
            uint* links = map + ec;
            if (st[SC_ST_LINKREADY] == 0u)
            {
                for (uint i = t; i < ec; i += SC_THREADS)
                {
                    uint at = p[SC_FILE_HEADER_WORDS + i];
                    links[3u * i] = p[at + 1u]; links[3u * i + 1u] = p[at + 2u]; links[3u * i + 2u] = i;
                }
                if (t == 0u) _spineSceneOver = 0u;
                DeviceMemoryBarrierWithGroupSync();
                for (uint i = t; i + 1u < ec; i += SC_THREADS)
                    if (_spineSceneLinkBefore(links + 3u * (i + 1u), links + 3u * i)) InterlockedOr(_spineSceneOver, 1u);
                DeviceMemoryBarrierWithGroupSync();
                if (_spineSceneOver != 0u) _spineSceneLinkSort(t, links, ec);
                if (t == 0u)
                {
                    st[SC_ST_LINK] = hangs ? 0u : _spineSceneLinkRun(links, ec, 1u);
                    st[SC_ST_LINKREADY] = 1u;
                }
                DeviceMemoryBarrierWithGroupSync();
            }
            uint cur = st[SC_ST_LINK];
            uint batch = min(ec - cur, max(16u, min(SPINE_CMDS / 4u, SPINE_VALUE_BYTES / 64u)));
            for (uint k = t; k < batch; k += SC_THREADS)
            {
                uint i = cur + k, under = links[3u * i], id = map[links[3u * i + 2u]];
                uint rank = i - _spineSceneLinkRun(links, ec, under);
                if (under != 0u) _spineTreeInsert(id, map[under - 1u], rank);
                else if (hangs) _spineTreeInsert(id, parent, 0x800000u + rank);
            }
            DeviceMemoryBarrierWithGroupSync();
            if (t == 0u)
            {
                st[SC_ST_LINK] = cur + batch;
                if (cur + batch >= ec)
                {
                    st[SC_ST_APPLY] = 0u;
                    st[SC_ST_PHASE] = SC_PHASE_APPLY;
                }
            }
        }
        """);
}
