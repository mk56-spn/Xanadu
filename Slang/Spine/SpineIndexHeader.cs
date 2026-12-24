using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The Slang for indexes (<see cref="SpineIndex"/>), in three places (Docs/xslang/spine.md §2.1): what every index
/// shares (key transforms, the radix steps) in the runtime module; per used index, its buffers, dirty mark and
/// binary-search lookups in the module of the package that declares its source, its slots link constants
/// (<see cref="SpineLink"/>); and the build pipeline (<see cref="SpineIndexBuild"/>), whose steps are the plan's own, in
/// the plan's text.
/// </summary>
internal static class SpineIndexHeader
{
    private const int Threads = SpineIndex.Threads;

    /// <summary>What every index shares, in the runtime module.</summary>
    public static string Shared => $$"""
        /// An index entry: the (normalised) key in the high 32 bits and the source entity id in the low 32.
        uint _spineIndexFloatKey(float v) { uint b = asuint(v); return (b & 0x80000000u) != 0u ? ~b : (b | 0x80000000u); }
        float _spineIndexFloatValue(uint k) { return asfloat((k & 0x80000000u) != 0u ? (k & 0x7FFFFFFFu) : ~k); }
        uint _spineIndexIntKey(int v) { return asuint(v) ^ 0x80000000u; }
        int _spineIndexIntValue(uint k) { return asint(k ^ 0x80000000u); }
        Entity _spineIndexEntityFromId(uint id)
        {
            if (id >= SPINE_ENTITIES || _spineNodes()[id].arch == SPINE_NONE) return ENTITY_NONE;
            Entity e = { id, _spineNodes()[id].rev };
            return e;
        }
        groupshared uint _spineIndexBits[32];
        groupshared uint _spineIndexBins[{{Threads}}];
        groupshared uint _spineIndexDigits[{{Threads}}];
        groupshared uint _spineIndexWarpBins[2048];
        groupshared uint _spineIndexScan[{{Threads}}];
        /// An index of `run` entries has been counted: past its room the world is held and the build runs again with more.
        void _spineIndexRoom(uint ordinal, uint run, uint room)
        {
            uint asks = (ordinal << 16u) | min(run, 0xFFFFu);
            if (run > room) _spineHold(SPINE_PB_AGAIN, SPINE_ERR_INDEX, asks);
            else if (run > room / 4u * 3u) _spineFail(SPINE_ERR_INDEX, asks);
        }
        """ + SharedRadix;

    /// <summary>An index's dirty mark, before its source's accessors (setters and CPU writes mark it).</summary>
    public static void Marks(StringBuilder sb, SpineIndexSlot slot)
    {
        sb.AppendLine($"uint* _spineIndexMeta_{slot.Name}() {{ {SpineAbi.SlotAt(SpineLink.Slot("xm", slot.Name))} return (uint*)_a; }}");
        sb.AppendLine($"void _spineIndexMark_{slot.Name}() {{ _spineIndexMeta_{slot.Name}()[2] = 1u; }}");
    }

    /// <summary>One used index's buffers and lookups, in its source's module, after its source's accessors.</summary>
    public static void Emit(StringBuilder sb, SpineIndexSlot slot)
    {
        string n = slot.Name;
        sb.AppendLine($$"""
            uint64_t* _spineIndexEntries_{{n}}() { {{SpineAbi.SlotAt(SpineLink.Slot("x", n))}} return (uint64_t*)_a; }
            uint64_t* _spineIndexSort_{{n}}() { {{SpineAbi.SlotAt(SpineLink.Slot("xs", n))}} return (uint64_t*)_a; }
            uint* _spineIndexValues_{{n}}() { {{SpineAbi.SlotAt(SpineLink.Slot("xv", n))}} return (uint*)_a; }
            uint* _spineIndexCounts_{{n}}() { {{SpineAbi.SlotAt(SpineLink.Slot("xc", n))}} return (uint*)_a; }
            """);
        EmitAtWrite(sb, slot);
        EmitLookups(sb, slot);
    }

    /// <summary>The plan's part: marking by a kind only known when the frame runs, and every index's build pipeline.</summary>
    public static string Plan(SpineIr ir, SpineSlots slots)
    {
        if (slots.Indexes.Count == 0)
            return "";
        var sb = new StringBuilder(8192);
        sb.AppendLine("void _spineIndexMarkKind(uint kind)\n{");
        foreach (SpineIndexSlot slot in slots.Indexes)
            if (slot.ComponentKind >= 0)
                sb.AppendLine($"    if (kind == {slot.ComponentKind}u) _spineIndexMark_{slot.Name}();");
        sb.AppendLine("    return;\n}");
        sb.AppendLine("void _spineIndexMarkAll()\n{");
        foreach (SpineIndexSlot slot in slots.Indexes)
            sb.AppendLine($"    _spineIndexMark_{slot.Name}();");
        sb.AppendLine("}");
        for (int ordinal = 0; ordinal < slots.Indexes.Count; ordinal++)
            SpineIndexBuild.Emit(sb, ir, slots.Indexes[ordinal], ir.Indexes[ordinal], slots, ordinal);
        return sb.ToString();
    }

    private static readonly string SharedRadix = $$"""
        /// The radix passes a build runs: bit p when pass p's 8-bit digit differs between some keys.
        uint _spineIndexPasses(uint keyAnd, uint keyOr)
        {
            uint diff = keyAnd ^ keyOr, passes = 0u;
            for (uint p = 0u; p < 4u; p++) if (((diff >> (p * 8u)) & 255u) != 0u) passes |= 1u << p;
            return passes;
        }
        /// Whether radix pass <pass>'s input (4: the last pass's output) is in the sort buffer: the gather writes the
        /// entries and every pass run before it flips them.
        bool _spineIndexOdd(uint passes, uint pass)
        {
            return (countbits(passes & ((1u << pass) - 1u) & 15u) & 1u) != 0u;
        }
        /// One 8-bit radix digit per block of {{Threads}} entries, into block-major counts.
        void _spineIndexRadixHist(uint t, uint block, uint pass, uint64_t* src, uint* counts, uint n)
        {
            _spineIndexBins[t] = 0u;
            DeviceMemoryBarrierWithGroupSync();
            uint idx = block * {{Threads}}u + t;
            uint d = 256u;
            if (idx < n) d = (uint(src[idx] >> 32u) >> (pass * 8u)) & 255u;
            bool same = WaveActiveAllEqual(d);
            if (same)
            {
                if (d < 256u && WaveIsFirstLane()) { uint prev; InterlockedAdd(_spineIndexBins[d], WaveGetLaneCount(), prev); }
            }
            else if (d < 256u)
            {
                uint prev; InterlockedAdd(_spineIndexBins[d], 1u, prev);
            }
            DeviceMemoryBarrierWithGroupSync();
            counts[block * {{Threads}}u + t] = _spineIndexBins[t];
        }
        /// Exclusive prefix over blocks and digits: counts[block, digit] becomes the digit's output base for that block.
        void _spineIndexRadixScan(uint t, uint* counts, uint n)
        {
            uint blocks = (n + {{Threads - 1}}u) >> {{System.Numerics.BitOperations.Log2((uint)Threads)}}u;
            uint d = t, total = 0u;
            for (uint b = 0u; b < blocks; b++) total += counts[b * {{Threads}}u + d];
            _spineIndexScan[d] = total;
            DeviceMemoryBarrierWithGroupSync();
            for (uint step = 1u; step < {{Threads}}u; step <<= 1u)
            {
                uint add = d >= step ? _spineIndexScan[d - step] : 0u;
                DeviceMemoryBarrierWithGroupSync();
                _spineIndexScan[d] += add;
                DeviceMemoryBarrierWithGroupSync();
            }
            uint base = _spineIndexScan[d] - total;
            for (uint b = 0u; b < blocks; b++)
            {
                uint c = counts[b * {{Threads}}u + d];
                counts[b * {{Threads}}u + d] = base;
                base += c;
            }
        }
        /// Stable scatter of one block, ranked within each wave and across the block's waves.
        void _spineIndexRadixScatter(uint t, uint block, uint pass, uint64_t* src, uint64_t* dst, uint* counts, uint n)
        {
            uint idx = block * {{Threads}}u + t;
            bool inside = idx < n;
            uint64_t pair = inside ? src[idx] : 0ull;
            uint d = inside ? ((uint(pair >> 32u) >> (pass * 8u)) & 255u) : 256u;
            _spineIndexDigits[t] = d;
            for (uint k = t; k < 2048u; k += {{Threads}}u) _spineIndexWarpBins[k] = 0u;
            DeviceMemoryBarrierWithGroupSync();
            uint lanes = WaveGetLaneCount(), warp = t / lanes;
            bool same = WaveActiveAllEqual(d);
            if (same)
            {
                if (d < 256u && WaveIsFirstLane()) _spineIndexWarpBins[warp * 256u + d] = lanes;
            }
            else if (d < 256u)
            {
                uint prev; InterlockedAdd(_spineIndexWarpBins[warp * 256u + d], 1u, prev);
            }
            DeviceMemoryBarrierWithGroupSync();
            if (!inside) return;
            uint rank = same ? t - warp * lanes : 0u;
            if (!same)
            {
                uint warpBase = warp * lanes;
                for (uint j = warpBase; j < t; j++) if (_spineIndexDigits[j] == d) rank++;
            }
            for (uint w = 0u; w < warp; w++) rank += _spineIndexWarpBins[w * 256u + d];
            dst[counts[block * {{Threads}}u + d] + rank] = pair;
        }
        /// Compacts the sorted entries' distinct keys into values, count in meta[1]; copies them into the entries first
        /// when they were left in the sort buffer.
        void _spineIndexCompactValues(uint t, uint64_t* sorted, uint64_t* entries, uint* values, uint* meta, uint n)
        {
            if (sorted != entries)
            {
                for (uint i = t; i < n; i += {{Threads}}u) entries[i] = sorted[i];
                DeviceMemoryBarrierWithGroupSync();
            }
            uint chunk = (n + {{Threads - 1}}u) / {{Threads}}u;
            uint lo = min(t * chunk, n), hi = min(lo + chunk, n), found = 0u;
            for (uint i = lo; i < hi; i++)
            {
                uint key = uint(entries[i] >> 32u);
                if (i == 0u || key != uint(entries[i - 1u] >> 32u)) found++;
            }
            _spineIndexScan[t] = found;
            DeviceMemoryBarrierWithGroupSync();
            if (t == 0u)
            {
                uint sum = 0u;
                for (uint k = 0u; k < {{Threads}}u; k++) { uint v = _spineIndexScan[k]; _spineIndexScan[k] = sum; sum += v; }
                meta[1] = sum;
            }
            DeviceMemoryBarrierWithGroupSync();
            uint at = _spineIndexScan[t];
            for (uint i = lo; i < hi; i++)
            {
                uint key = uint(entries[i] >> 32u);
                if (i == 0u || key != uint(entries[i - 1u] >> 32u)) { values[at] = key; at++; }
            }
        }
        """;

    /// <summary>For an active indexed component, <c>at</c> helpers that mark the index dirty before handing out the pointer.</summary>
    private static void EmitAtWrite(StringBuilder sb, SpineIndexSlot slot)
    {
        if (slot.ComponentKind < 0)
            return;
        string n = slot.Name;
        sb.AppendLine($$"""
            {{n}}* _spineAtWrite_{{n}}(uint id) { _spineIndexMark_{{n}}(); return _spineAt_{{n}}(id); }
            {{n}}* _spineAtWrite_{{n}}(Entity e) { _spineIndexMark_{{n}}(); return _spineAt_{{n}}(e); }
            """);
    }

    private static void EmitLookups(StringBuilder sb, SpineIndexSlot slot)
    {
        string n = slot.Name;
        string Lower = $"_spineIndexLower_{n}", Upper = $"_spineIndexUpper_{n}", Entries = $"_spineIndexEntries_{n}";
        string Values = $"_spineIndexValues_{n}", Meta = $"_spineIndexMeta_{n}";
        sb.AppendLine($$"""
            uint {{Lower}}(uint key)
            {
                uint lo = 0u, hi = {{Meta}}()[0];
                uint64_t target = uint64_t(key) << 32u;
                while (lo < hi)
                {
                    uint mid = (lo + hi) >> 1u;
                    if ({{Entries}}()[mid] < target) lo = mid + 1u; else hi = mid;
                }
                return lo;
            }
            uint {{Upper}}(uint key)
            {
                uint lo = 0u, hi = {{Meta}}()[0];
                uint64_t target = (uint64_t(key) << 32u) | uint64_t(0xFFFFFFFFu);
                while (lo < hi)
                {
                    uint mid = (lo + hi) >> 1u;
                    if ({{Entries}}()[mid] <= target) lo = mid + 1u; else hi = mid;
                }
                return lo;
            }
            uint _spineIndexValueCount_{{n}}() { return {{Meta}}()[1]; }
            """);
        if (slot.Kind == ComponentIndexKind.Link)
        {
            sb.AppendLine($$"""
                uint _spineIncomingCount_{{n}}(Entity target)
                {
                    uint key = target.id;
                    return {{Upper}}(key) - {{Lower}}(key);
                }
                Entity _spineIncomingEntity_{{n}}(Entity target, uint i)
                {
                    uint key = target.id;
                    uint lo = {{Lower}}(key), hi = {{Upper}}(key);
                    if (i >= hi - lo) return ENTITY_NONE;
                    return _spineIndexEntityFromId(uint({{Entries}}()[lo + i] & 0xFFFFFFFFull));
                }
                Entity _spineIndexValue_{{n}}(uint i)
                {
                    if (i >= {{Meta}}()[1]) return ENTITY_NONE;
                    return _spineIndexEntityFromId({{Values}}()[i]);
                }
                """);
            return;
        }
        string V = slot.ValueType;
        string KeyFn = V switch { "int" => $"_spineIndexIntKey({V}(v))", "float" => $"_spineIndexFloatKey({V}(v))", _ => "uint(v)" };
        string Decode = V switch { "int" => "_spineIndexIntValue(k)", "float" => "_spineIndexFloatValue(k)", _ => "k" };
        sb.AppendLine($$"""
            uint _spineIndexKey_{{n}}({{V}} v) { return {{KeyFn}}; }
            uint _spineIndexCount_{{n}}({{V}} v)
            {
                uint key = _spineIndexKey_{{n}}(v);
                return {{Upper}}(key) - {{Lower}}(key);
            }
            Entity _spineIndexEntity_{{n}}({{V}} v, uint i)
            {
                uint key = _spineIndexKey_{{n}}(v);
                uint lo = {{Lower}}(key), hi = {{Upper}}(key);
                if (i >= hi - lo) return ENTITY_NONE;
                return _spineIndexEntityFromId(uint({{Entries}}()[lo + i] & 0xFFFFFFFFull));
            }
            uint _spineIndexRangeCount_{{n}}({{V}} minV, {{V}} maxV)
            {
                if (minV > maxV) return 0u;
                return {{Upper}}(_spineIndexKey_{{n}}(maxV)) - {{Lower}}(_spineIndexKey_{{n}}(minV));
            }
            Entity _spineIndexRangeEntity_{{n}}({{V}} minV, {{V}} maxV, uint i)
            {
                if (minV > maxV) return ENTITY_NONE;
                uint lo = {{Lower}}(_spineIndexKey_{{n}}(minV)), hi = {{Upper}}(_spineIndexKey_{{n}}(maxV));
                if (i >= hi - lo) return ENTITY_NONE;
                return _spineIndexEntityFromId(uint({{Entries}}()[lo + i] & 0xFFFFFFFFull));
            }
            {{V}} _spineIndexValue_{{n}}(uint i)
            {
                if (i >= {{Meta}}()[1]) return ({{V}})0;
                uint k = {{Values}}()[i];
                return {{Decode}};
            }
            """);
    }
}
