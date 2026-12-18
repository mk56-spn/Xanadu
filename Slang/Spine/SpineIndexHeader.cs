using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The shared header's part for indexes (<see cref="SpineIndex"/>): per used index, its buffers, dirty marks, the
/// multi-workgroup radix build (<see cref="SpineIndexBuild"/>) and the binary-search lookups. A plan with no used index
/// gets not one line.
/// </summary>
internal static class SpineIndexHeader
{
    private const int Threads = SpineIndex.Threads;

    /// <summary>Dirty hooks emitted before the world's component accessors, so setters and CPU writes can mark an index.</summary>
    public static string Marks(SpineIr ir, SpineSlots slots)
    {
        if (slots.Indexes.Count == 0)
            return "";
        var sb = new StringBuilder(1024);
        foreach (SpineIndexSlot slot in slots.Indexes)
            sb.AppendLine($"uint* _spineIndexMeta_{slot.Name}() {{ {SpineAbi.SlotAddr(slot.MetaBdaSlot)} return (uint*)_a; }}");
        foreach (SpineIndexSlot slot in slots.Indexes)
            sb.AppendLine($"void _spineIndexMark_{slot.Name}() {{ _spineIndexMeta_{slot.Name}()[2] = 1u; }}");
        sb.AppendLine("void _spineIndexMarkKind(uint kind)\n{");
        foreach (SpineIndexSlot slot in slots.Indexes)
            if (slot.ComponentKind >= 0)
                sb.AppendLine($"    if (kind == {slot.ComponentKind}u) _spineIndexMark_{slot.Name}();");
        sb.AppendLine("    return;\n}");
        sb.AppendLine("void _spineIndexMarkAll()\n{");
        foreach (SpineIndexSlot slot in slots.Indexes)
            sb.AppendLine($"    _spineIndexMark_{slot.Name}();");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>The index helpers in the shared header: key transforms, buffers, build and lookups; empty without indexes.</summary>
    public static string Emit(SpineIr ir, SpineSlots slots)
    {
        if (slots.Indexes.Count == 0)
            return "";
        var sb = new StringBuilder(8192);
        sb.AppendLine($$"""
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
            """);
        sb.AppendLine(SharedRadix(slots));
        for (int ordinal = 0; ordinal < slots.Indexes.Count; ordinal++)
        {
            SpineIndexSlot slot = slots.Indexes[ordinal];
            SpineIndexSource source = ir.Indexes[ordinal];
            EmitIndex(sb, ir, slot, source, slots, ordinal);
        }
        return sb.ToString();
    }

    private static string SharedRadix(SpineSlots slots) => $$"""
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
        /// Compacts the sorted entries' distinct keys into values, count in meta[1].
        void _spineIndexCompactValues(uint t, uint64_t* entries, uint* values, uint* meta, uint n)
        {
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

    private static void EmitIndex(StringBuilder sb, SpineIr ir, SpineIndexSlot slot, SpineIndexSource source, SpineSlots slots, int ordinal)
    {
        string n = slot.Name;
        string Entries = $"_spineIndexEntries_{n}", Sort = $"_spineIndexSort_{n}", Values = $"_spineIndexValues_{n}", Counts = $"_spineIndexCounts_{n}";
        sb.AppendLine($$"""
            uint64_t* {{Entries}}() { {{SpineAbi.SlotAddr(slot.EntriesBdaSlot)}} return (uint64_t*)_a; }
            uint64_t* {{Sort}}() { {{SpineAbi.SlotAddr(slot.SortBdaSlot)}} return (uint64_t*)_a; }
            uint* {{Values}}() { {{SpineAbi.SlotAddr(slot.ValuesBdaSlot)}} return (uint*)_a; }
            uint* {{Counts}}() { {{SpineAbi.SlotAddr(slot.CountsBdaSlot)}} return (uint*)_a; }
            """);
        SpineIndexBuild.Emit(sb, ir, slot, source, slots, ordinal);
        EmitAtWrite(sb, slot);
        EmitLookups(sb, slot);
    }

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
