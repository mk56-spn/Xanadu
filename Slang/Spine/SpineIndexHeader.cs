using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The shared header's part for indexes (<see cref="SpineIndex"/>): per used index, the buffers' accessors, the push and
/// gather, the build step (gather, bitonic sort, distinct values) and the binary-search lookups. A plan with no used
/// index gets not one line.
/// </summary>
internal static class SpineIndexHeader
{
    private const int Threads = SpineIndex.Threads;

    public static string Emit(SpineIr ir, SpineSlots slots)
    {
        if (slots.Indexes.Count == 0)
            return "";
        var sb = new StringBuilder(8192);
        sb.AppendLine($$"""
            /// An index entry: the (normalised) key in the high 32 bits and the source entity id in the low 32.
            static const uint64_t _spineIndexSentinel = (uint64_t(0xFFFFFFFFu) << 32u) | uint64_t(0xFFFFFFFFu);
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
            groupshared uint _spineIndexScan[{{Threads}}];
            groupshared uint _spineIndexOffset[{{Threads}}];
            /// Compacts the distinct keys of the sorted entries [0, n) into `values`, their count in `meta[1]`.
            void _spineIndexCompact(uint64_t* entries, uint n, uint* values, uint* meta, uint t)
            {
                uint chunk = (n + {{Threads - 1}}u) / {{Threads}}u;
                uint start = t * chunk, end = min(start + chunk, n);
                uint found = 0u;
                for (uint i = start; i < end; i++)
                {
                    uint key = uint(entries[i] >> 32u);
                    if (i == 0u || key != uint(entries[i - 1u] >> 32u)) found++;
                }
                _spineIndexScan[t] = found;
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u)
                {
                    uint sum = 0u;
                    for (uint k = 0u; k < {{Threads}}u; k++) { _spineIndexOffset[k] = sum; sum += _spineIndexScan[k]; }
                    meta[1] = sum;
                }
                DeviceMemoryBarrierWithGroupSync();
                uint at = _spineIndexOffset[t];
                for (uint i = start; i < end; i++)
                {
                    uint key = uint(entries[i] >> 32u);
                    if (i == 0u || key != uint(entries[i - 1u] >> 32u)) { values[at] = key; at++; }
                }
                DeviceMemoryBarrierWithGroupSync();
            }
            """);
        for (int ordinal = 0; ordinal < slots.Indexes.Count; ordinal++)
        {
            SpineIndexSlot slot = slots.Indexes[ordinal];
            SpineIndexSource source = ir.Indexes[ordinal];
            EmitIndex(sb, slot, source, slots, ordinal);
        }
        return sb.ToString();
    }

    private static void EmitIndex(StringBuilder sb, SpineIndexSlot slot, SpineIndexSource source, SpineSlots slots, int ordinal)
    {
        string n = slot.Name;
        string Entries = $"_spineIndexEntries_{n}", Values = $"_spineIndexValues_{n}", Meta = $"_spineIndexMeta_{n}";
        string Push = $"_spineIndexPush_{n}", Gather = $"_spineIndexGather_{n}", Build = $"_spineIndexBuild_{n}";
        string Lower = $"_spineIndexLower_{n}", Upper = $"_spineIndexUpper_{n}";
        sb.AppendLine($$"""
            uint64_t* {{Entries}}() { {{SpineAbi.SlotAddr(slot.EntriesBdaSlot)}} return (uint64_t*)_a; }
            uint* {{Values}}() { {{SpineAbi.SlotAddr(slot.ValuesBdaSlot)}} return (uint*)_a; }
            uint* {{Meta}}() { {{SpineAbi.SlotAddr(slot.MetaBdaSlot)}} return (uint*)_a; }
            void {{Push}}(uint key, uint id)
            {
                uint i;
                InterlockedAdd({{Meta}}()[2], 1u, i);
                if (i >= {{slot.Capacity}}u) { _spineFail(SPINE_ERR_INDEX, ({{ordinal}}u << 16u) | min(i + 1u, 0xFFFFu)); return; }
                {{Entries}}()[i] = (uint64_t(key) << 32u) | uint64_t(id);
            }
            """);
        EmitGather(sb, slot, source, slots, Gather, Push);
        sb.AppendLine($$"""
            void {{Build}}(uint t)
            {
                uint* meta = {{Meta}}();
                if (t == 0u) { meta[0] = 0u; meta[1] = 0u; meta[2] = 0u; }
                DeviceMemoryBarrierWithGroupSync();
                {{Gather}}(t);
                DeviceMemoryBarrierWithGroupSync();
                uint n = min(meta[2], {{slot.Capacity}}u);
                if (t == 0u) meta[0] = n;
                uint64_t* e = {{Entries}}();
                uint size = 1u;
                while (size < n) size <<= 1u;
                for (uint i = n + t; i < size; i += {{Threads}}u) e[i] = _spineIndexSentinel;
                DeviceMemoryBarrierWithGroupSync();
                for (uint k = 2u; k <= size; k <<= 1u)
                {
                    for (uint j = k >> 1u; j > 0u; j >>= 1u)
                    {
                        for (uint i = t; i < size; i += {{Threads}}u)
                        {
                            uint l = i ^ j;
                            if (l <= i) continue;
                            uint64_t x = e[i], y = e[l];
                            bool rising = (i & k) == 0u;
                            if ((x > y) == rising) { e[i] = y; e[l] = x; }
                        }
                        DeviceMemoryBarrierWithGroupSync();
                    }
                }
                DeviceMemoryBarrierWithGroupSync();
                _spineIndexCompact(e, n, {{Values}}(), meta, t);
            }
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
            """);
        EmitLookups(sb, slot);
    }

    /// <summary>The gather for a component's columns (or another feature's statements in <see cref="SpineIndexSource.Gather"/>).</summary>
    private static void EmitGather(StringBuilder sb, SpineIndexSlot slot, SpineIndexSource source, SpineSlots slots, string gatherFn, string pushFn)
    {
        sb.AppendLine($"void {gatherFn}(uint t)");
        sb.AppendLine("{");
        if (source.Component is null)
        {
            sb.AppendLine(source.Gather ?? "");
        }
        else
        {
            string comp = source.Component, field = source.Field!;
            SpineComponentSlot colon = slots.Components.First(slot => slot.Name == comp);
            string kind = colon.Kind.ToString();
            sb.AppendLine($$"""
                    uint archs = min(_spineWorld()->archCount, SPINE_ARCHS);
                    for (uint a = 0u; a < archs; a++)
                    {
                        if (!_spineArchHas(a, {{kind}}u)) continue;
                        uint count = _spineArch(a)[SPINE_A_COUNT];
                        uint64_t col = _spineColumn(a, {{kind}}u);
                        for (uint r = t; r < count; r += {{Threads}}u)
                        {
                            uint id = _spineIds(a)[r] & ~SPINE_LEAVING;
                            if (id >= SPINE_ENTITIES) continue;
                            {{comp}} c = *({{comp}}*)(col + uint64_t(r) * _spineStride_{{comp}});
                            {{PushCode(slot, field, pushFn)}}
                        }
                    }
                """);
        }
        sb.AppendLine("}");
    }

    /// <summary>Slang code reading a component row's <paramref name="field"/> and pushing its row (a link with no target is skipped).</summary>
    private static string PushCode(SpineIndexSlot slot, string field, string pushFn)
    {
        if (slot.Kind == ComponentIndexKind.Link)
            return $"Entity _tg = c.{field}; if (_tg.id != SPINE_NONE) {pushFn}(_tg.id, id);";
        return slot.ValueType switch
        {
            "int" => $"int _v = c.{field}; {pushFn}(_spineIndexIntKey(_v), id);",
            "float" => $"float _v = c.{field}; {pushFn}(_spineIndexFloatKey(_v), id);",
            _ => $"uint _v = c.{field}; {pushFn}(_v, id);",
        };
    }

    /// <summary>The type's lookup functions: key normalisation, count, i-th entity, range, distinct values, incoming links.</summary>
    private static void EmitLookups(StringBuilder sb, SpineIndexSlot slot)
    {
        string n = slot.Name;
        string Lower = $"_spineIndexLower_{n}", Upper = $"_spineIndexUpper_{n}", Entries = $"_spineIndexEntries_{n}";
        string Values = $"_spineIndexValues_{n}", Meta = $"_spineIndexMeta_{n}";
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
                uint _spineIndexValueCount_{{n}}() { return {{Meta}}()[1]; }
                Entity _spineIndexValue_{{n}}(uint i)
                {
                    if (i >= {{Meta}}()[1]) return ENTITY_NONE;
                    return _spineIndexEntityFromId({{Values}}()[i]);
                }
                """);
            return;
        }
        string V = slot.ValueType;
        string KeyFn = V switch { "int" => $"_spineIndexIntKey({V}(v))", "float" => $"_spineIndexFloatKey({V}(v))", _ => $"uint(v)" };
        string Decode = V switch { "int" => $"_spineIndexIntValue(k)", "float" => $"_spineIndexFloatValue(k)", _ => "k" };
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
            uint _spineIndexValueCount_{{n}}() { return {{Meta}}()[1]; }
            {{V}} _spineIndexValue_{{n}}(uint i)
            {
                if (i >= {{Meta}}()[1]) return ({{V}})0;
                uint k = {{Values}}()[i];
                return {{Decode}};
            }
            """);
    }
}
