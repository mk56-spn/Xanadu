using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The generated Slang for one index's GPU build pipeline (<see cref="SpineIndex"/>): a one-thread gate that clears the
/// dirty flag and schedules the phases only when something changed, a gather (an id scan in multi-workgroup steps for a
/// component, a two-pass gather for another feature's rows), stable 8-bit radix passes over the key with entries
/// already in ascending source id order, and a distinct-values compaction. A component's gather reduces its keys' AND and
/// OR, and a one-thread step after it schedules only the passes whose digit differs between keys (none when every key
/// is equal, one for keys under 256); another feature's source runs all four. After an odd number of passes the sorted
/// entries are in the sort buffer, and the compaction copies them back. Every phase is indirect with its args
/// written by the gate or the previous scheduling step, so a clean frame runs only the gate.
/// </summary>
internal static class SpineIndexBuild
{
    private const int Threads = SpineIndex.Threads;
    private const int Log2Threads = 8;

    /// <summary>Meta words past the shared four: the AND and OR of every gathered key, and the passes that run.</summary>
    internal const int MetaKeyAnd = 4, MetaKeyOr = 5, MetaPasses = 6;

    public static string GatherFn(string n) => $"_spineIndexGather_{n}";
    public static string GatherHistFn(string n) => $"_spineIndexGatherHist_{n}";
    public static string GatherScanFn(string n) => $"_spineIndexGatherScan_{n}";
    public static string GatherScatterFn(string n) => $"_spineIndexGatherScatter_{n}";
    public static string GatherDoneFn(string n) => $"_spineIndexGatherDone_{n}";
    public static string HistFn(string n) => $"_spineIndexHist_{n}";
    public static string ScanFn(string n) => $"_spineIndexRadixScan_{n}";
    public static string ScatterFn(string n) => $"_spineIndexRadixScatter_{n}";
    public static string ValuesFn(string n) => $"_spineIndexRadixValues_{n}";

    private static string ClearArgsFn(string n) => $"_spineIndexClearArgs_{n}";
    private static string ScheduleFn(string n) => $"_spineIndexSchedule_{n}";
    private static string HitFn(string n) => $"_spineIndexHit_{n}";
    private static string SourceKeyFn(string n) => $"_spineIndexSourceKey_{n}";
    private static string PushFn(string n) => $"_spineIndexPush_{n}";

    public static void Emit(StringBuilder sb, SpineIr ir, SpineIndexSlot slot, SpineIndexSource source, SpineSlots slots, int ordinal)
    {
        string n = slot.Name;
        Dictionary<string, int> phaseArgs = [];
        foreach ((string phase, string _) in SpineIndex.Phases(source))
            phaseArgs[phase] = StepIndex(ir, SpineIndex.PhaseStep(n, phase));
        EmitScheduleAndClear(sb, n, phaseArgs);
        if (source.Component is null)
            EmitExternalGather(sb, slot, source, ordinal);
        else
            EmitComponentGather(sb, slot, source, slots, ordinal);
        EmitGate(sb, slot, source, phaseArgs);
        EmitRadix(sb, slot);
        EmitValues(sb, slot);
    }

    private static int StepIndex(SpineIr ir, string name)
    {
        for (int i = 0; i < ir.Doll1Systems.Count; i++)
            if (ir.Doll1Systems[i].Name == name)
                return i;
        throw new System.InvalidOperationException($"spine index: no step {name}");
    }

    private static void EmitScheduleAndClear(StringBuilder sb, string n, Dictionary<string, int> phaseArgs)
    {
        sb.AppendLine($"void {ClearArgsFn(n)}()\n{{");
        foreach (int at in phaseArgs.Values)
            sb.AppendLine($"    _spineArgs()[{at}u] = uint4(0u, 1u, 1u, 0u);");
        sb.AppendLine("}");
        sb.AppendLine($"void {ScheduleFn(n)}(uint n, uint passes)\n{{");
        sb.AppendLine($"    {ClearArgsFn(n)}();");
        sb.AppendLine($"    _spineIndexMeta_{n}()[{MetaPasses}u] = passes;");
        sb.AppendLine("    if (n == 0u) return;");
        sb.AppendLine($"    uint blocks = (n + {Threads - 1}u) >> {Log2Threads}u;");
        for (int p = 0; p < SpineIndex.RadixPasses; p++)
        {
            sb.AppendLine($"    if ((passes & {1 << p}u) != 0u)");
            sb.AppendLine("    {");
            sb.AppendLine($"        _spineArgs()[{phaseArgs[$"h{p}"]}u] = uint4(blocks, 1u, 1u, 0u);");
            sb.AppendLine($"        _spineArgs()[{phaseArgs[$"s{p}"]}u] = uint4(1u, 1u, 1u, 0u);");
            sb.AppendLine($"        _spineArgs()[{phaseArgs[$"w{p}"]}u] = uint4(blocks, 1u, 1u, 0u);");
            sb.AppendLine("    }");
        }
        sb.AppendLine($"    _spineArgs()[{phaseArgs["v"]}u] = uint4(1u, 1u, 1u, 0u);");
        sb.AppendLine("}");
    }

    private static void EmitGate(StringBuilder sb, SpineIndexSlot slot, SpineIndexSource source, Dictionary<string, int> phaseArgs)
    {
        string n = slot.Name;
        sb.AppendLine($"void {SpineIndex.GateFn(n)}(uint t)\n{{");
        sb.AppendLine("    if (t != 0u) return;");
        sb.AppendLine($"    uint* meta = _spineIndexMeta_{n}();");
        sb.AppendLine("    if (meta[2] == 0u) return;");
        sb.AppendLine("    meta[2] = 0u; meta[0] = 0u; meta[1] = 0u; meta[3] = 0u;");
        sb.AppendLine($"    meta[{MetaKeyAnd}u] = 0xFFFFFFFFu; meta[{MetaKeyOr}u] = 0u; meta[{MetaPasses}u] = 0u;");
        sb.AppendLine($"    {ClearArgsFn(n)}();");
        if (source.Component is null)
        {
            sb.AppendLine($"    _spineArgs()[{phaseArgs["g"]}u] = uint4(1u, 1u, 1u, 0u);");
        }
        else
        {
            sb.AppendLine($"    uint ids = min(_spineWorld()->sequenceId, SPINE_ENTITIES);");
            sb.AppendLine($"    uint blocks = (ids + {Threads - 1}u) >> {Log2Threads}u;");
            sb.AppendLine("    if (blocks != 0u)");
            sb.AppendLine("    {");
            sb.AppendLine($"        _spineArgs()[{phaseArgs["g0"]}u] = uint4(blocks, 1u, 1u, 0u);");
            sb.AppendLine($"        _spineArgs()[{phaseArgs["g1"]}u] = uint4(1u, 1u, 1u, 0u);");
            sb.AppendLine($"        _spineArgs()[{phaseArgs["g2"]}u] = uint4(blocks, 1u, 1u, 0u);");
            sb.AppendLine($"        _spineArgs()[{phaseArgs["g3"]}u] = uint4(1u, 1u, 1u, 0u);");
            sb.AppendLine("    }");
        }
        sb.AppendLine("}");
    }

    private static void EmitComponentGather(StringBuilder sb, SpineIndexSlot slot, SpineIndexSource source, SpineSlots slots, int ordinal)
    {
        string n = slot.Name, cap = $"{slot.Capacity}u";
        SpineComponentSlot comp = slots.Components.First(c => c.Name == source.Component);
        int kind = comp.Kind;
        string compName = comp.Name, field = source.Field!;
        if (slot.Kind == ComponentIndexKind.Link)
        {
            sb.AppendLine($$"""
                bool {{HitFn(n)}}(uint id)
                {
                    if (!_spineHasKind(id, {{kind}}u)) return false;
                    return _spineAt_{{compName}}(id)->{{field}}.id != SPINE_NONE;
                }
                uint {{SourceKeyFn(n)}}(uint id) { return _spineAt_{{compName}}(id)->{{field}}.id; }
                """);
        }
        else
        {
            string keyExpr = slot.ValueType switch
            {
                "int" => $"_spineIndexIntKey(_spineAt_{compName}(id)->{field})",
                "float" => $"_spineIndexFloatKey(_spineAt_{compName}(id)->{field})",
                _ => $"_spineAt_{compName}(id)->{field}",
            };
            sb.AppendLine($$"""
                bool {{HitFn(n)}}(uint id) { return _spineHasKind(id, {{kind}}u); }
                uint {{SourceKeyFn(n)}}(uint id) { return {{keyExpr}}; }
                """);
        }
        sb.AppendLine($$"""
            void {{GatherHistFn(n)}}(uint t, uint block)
            {
                uint ids = min(_spineWorld()->sequenceId, SPINE_ENTITIES);
                uint id = block * {{Threads}}u + t;
                bool hit = id < ids && {{HitFn(n)}}(id);
                uint lanes = WaveGetLaneCount(), wc = WaveActiveCountBits(hit);
                if (WaveIsFirstLane()) _spineIndexBits[t / lanes] = wc;
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u)
                {
                    uint warps = {{Threads}}u / lanes, sum = 0u;
                    for (uint w = 0u; w < warps; w++) sum += _spineIndexBits[w];
                    _spineIndexCounts_{{n}}()[block] = sum;
                }
            }
            void {{GatherScanFn(n)}}(uint t)
            {
                uint ids = min(_spineWorld()->sequenceId, SPINE_ENTITIES);
                uint blocks = (ids + {{Threads - 1}}u) >> {{Log2Threads}}u;
                uint chunk = (blocks + {{Threads - 1}}u) / {{Threads}}u;
                uint lo = min(t * chunk, blocks), hi = min(lo + chunk, blocks), sum = 0u;
                for (uint b = lo; b < hi; b++) sum += _spineIndexCounts_{{n}}()[b];
                _spineIndexScan[t] = sum;
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u)
                {
                    uint run = 0u;
                    for (uint k = 0u; k < {{Threads}}u; k++) { uint v = _spineIndexScan[k]; _spineIndexScan[k] = run; run += v; }
                    uint* meta = _spineIndexMeta_{{n}}();
                    meta[0] = min(run, {{cap}});
                    if (run > {{cap}}) _spineFail(SPINE_ERR_INDEX, ({{ordinal}}u << 16u) | min(run, 0xFFFFu));
                }
                DeviceMemoryBarrierWithGroupSync();
                uint at = _spineIndexScan[t];
                for (uint b = lo; b < hi; b++) { uint v = _spineIndexCounts_{{n}}()[b]; _spineIndexCounts_{{n}}()[b] = at; at += v; }
            }
            void {{GatherScatterFn(n)}}(uint t, uint block)
            {
                uint ids = min(_spineWorld()->sequenceId, SPINE_ENTITIES);
                uint id = block * {{Threads}}u + t;
                bool hit = id < ids && {{HitFn(n)}}(id);
                uint key = hit ? {{SourceKeyFn(n)}}(id) : 0u;
                uint lanes = WaveGetLaneCount(), warp = t / lanes;
                uint local = WavePrefixSum(hit ? 1u : 0u), total = WaveActiveCountBits(hit);
                uint keyAnd = WaveActiveBitAnd(hit ? key : 0xFFFFFFFFu), keyOr = WaveActiveBitOr(key);
                if (WaveIsFirstLane()) { _spineIndexBits[warp] = total; _spineIndexBins[warp] = keyAnd; _spineIndexDigits[warp] = keyOr; }
                DeviceMemoryBarrierWithGroupSync();
                uint all = 0xFFFFFFFFu, any = 0u;
                if (t == 0u)
                {
                    uint warps = {{Threads}}u / lanes, run = 0u;
                    for (uint w = 0u; w < warps; w++)
                    {
                        uint v = _spineIndexBits[w]; _spineIndexBits[w] = run; run += v;
                        all &= _spineIndexBins[w]; any |= _spineIndexDigits[w];
                    }
                }
                DeviceMemoryBarrierWithGroupSync();
                if (hit)
                {
                    uint at = _spineIndexCounts_{{n}}()[block] + _spineIndexBits[warp] + local;
                    if (at < {{cap}}) _spineIndexEntries_{{n}}()[at] = (uint64_t(key) << 32u) | uint64_t(id);
                }
                // The keys' AND and OR over every block decide which radix passes run (GatherDone); off the barrier's path.
                uint* meta = _spineIndexMeta_{{n}}();
                if (all != 0xFFFFFFFFu) InterlockedAnd(meta[{{MetaKeyAnd}}u], all);
                if (any != 0u) InterlockedOr(meta[{{MetaKeyOr}}u], any);
            }
            void {{GatherDoneFn(n)}}(uint t)
            {
                if (t != 0u) return;
                uint* meta = _spineIndexMeta_{{n}}();
                {{ScheduleFn(n)}}(meta[0], _spineIndexPasses(meta[{{MetaKeyAnd}}u], meta[{{MetaKeyOr}}u]));
            }
            """);
    }

    private static void EmitExternalGather(StringBuilder sb, SpineIndexSlot slot, SpineIndexSource source, int ordinal)
    {
        string n = slot.Name, cap = $"{slot.Capacity}u";
        string body = source.Gather ?? throw new XsError("spine", 0, $"index {n}: another feature's source has no gather body");
        sb.AppendLine($$"""
            static uint _spineIndexGatherMode_{{n}} = 0u;
            static uint _spineIndexGatherLocal_{{n}} = 0u;
            static uint _spineIndexGatherAt_{{n}} = 0u;
            void {{PushFn(n)}}(uint key, uint id)
            {
                if (_spineIndexGatherMode_{{n}} == 0u) { _spineIndexGatherLocal_{{n}}++; return; }
                uint at = _spineIndexGatherAt_{{n}}++;
                if (at < {{cap}}) _spineIndexEntries_{{n}}()[at] = (uint64_t(key) << 32u) | uint64_t(id);
            }
            void {{GatherFn(n)}}(uint t)
            {
                uint* meta = _spineIndexMeta_{{n}}();
                _spineIndexGatherMode_{{n}} = 0u;
                _spineIndexGatherLocal_{{n}} = 0u;
                {
            {{body}}
                }
                _spineIndexScan[t] = _spineIndexGatherLocal_{{n}};
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u)
                {
                    uint run = 0u;
                    for (uint k = 0u; k < {{Threads}}u; k++) { uint v = _spineIndexScan[k]; _spineIndexScan[k] = run; run += v; }
                    meta[0] = min(run, {{cap}});
                    if (run > {{cap}}) _spineFail(SPINE_ERR_INDEX, ({{ordinal}}u << 16u) | min(run, 0xFFFFu));
                }
                DeviceMemoryBarrierWithGroupSync();
                _spineIndexGatherMode_{{n}} = 1u;
                _spineIndexGatherAt_{{n}} = _spineIndexScan[t];
                {
            {{body}}
                }
                if (t == 0u) {{ScheduleFn(n)}}(meta[0], 15u);
            }
            """);
    }

    private static void EmitRadix(StringBuilder sb, SpineIndexSlot slot)
    {
        string n = slot.Name;
        sb.AppendLine($$"""
            void {{HistFn(n)}}(uint t, uint block, uint pass)
            {
                uint64_t* src = _spineIndexOdd(_spineIndexMeta_{{n}}()[{{MetaPasses}}u], pass) ? _spineIndexSort_{{n}}() : _spineIndexEntries_{{n}}();
                _spineIndexRadixHist(t, block, pass, src, _spineIndexCounts_{{n}}(), _spineIndexMeta_{{n}}()[0]);
            }
            void {{ScanFn(n)}}(uint t, uint pass)
            {
                _spineIndexRadixScan(t, _spineIndexCounts_{{n}}(), _spineIndexMeta_{{n}}()[0]);
            }
            void {{ScatterFn(n)}}(uint t, uint block, uint pass)
            {
                uint64_t* src = _spineIndexEntries_{{n}}();
                uint64_t* dst = _spineIndexSort_{{n}}();
                if (_spineIndexOdd(_spineIndexMeta_{{n}}()[{{MetaPasses}}u], pass)) { src = _spineIndexSort_{{n}}(); dst = _spineIndexEntries_{{n}}(); }
                _spineIndexRadixScatter(t, block, pass, src, dst, _spineIndexCounts_{{n}}(), _spineIndexMeta_{{n}}()[0]);
            }
            """);
    }

    private static void EmitValues(StringBuilder sb, SpineIndexSlot slot)
    {
        string n = slot.Name;
        sb.AppendLine($$"""
            void {{ValuesFn(n)}}(uint t)
            {
                uint* meta = _spineIndexMeta_{{n}}();
                bool odd = _spineIndexOdd(meta[{{MetaPasses}}u], 4u);
                _spineIndexCompactValues(t, odd ? _spineIndexSort_{{n}}() : _spineIndexEntries_{{n}}(), _spineIndexEntries_{{n}}(), _spineIndexValues_{{n}}(), meta, meta[0]);
                if (t == 0u) {{ClearArgsFn(n)}}();
            }
            """);
    }
}
