using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Typed events on the Spine (Docs/xslang/spine.md §9.4d): an event is a row type and a one-frame stream sized by its
/// capacity. Emitters write their rows with a sort key (their system's index in program order, their thread's index,
/// that thread's emit number); between the last emitter and the first consumer a generated sort step orders the stream
/// by that key, so consumers see the same order every run. The CPU never learns a stream's count.
/// </summary>
public static class SpineEvents
{
    /// <summary>The rows a frame an event holds without a capacity written (<c>event Hit { … }</c>).</summary>
    public const int DefaultCapacity = 4096;

    /// <summary>The largest capacity one sort workgroup handles; a larger stream is a compile error for now.</summary>
    public const int MaxCapacity = 16384;

    /// <summary>Threads of one event's sort step (one workgroup).</summary>
    public const int SortThreads = 1024;

    /// <summary>The generated sort step's name starts this way (starts <c>xanadu</c>: hidden from the graph).</summary>
    internal const string SortPrefix = "xanaduEventSort_";

    /// <summary>The generated sort step's name for <paramref name="name"/>.</summary>
    public static string SortStep(string name) => SortPrefix + name;

    internal static string EmitFn(string name) => $"_spineEventEmit_{name}";
    internal static string CountFn(string name) => $"_spineEventCount_{name}";
    internal static string CountPtrFn(string name) => $"_spineEventCountPtr_{name}";
    internal static string DataFn(string name) => $"_spineEvent_{name}";
    internal static string OrderFn(string name) => $"_spineEventOrder_{name}";
    internal static string GetFn(string name) => $"_spineEventGet_{name}";
    internal static string SortFn(string name) => $"_spineEventSort_{name}";
    internal static string Counter(string name) => $"_spineEmit_{name}";

    /// <summary>Whether <paramref name="body"/> holds <c>emit Event(…)</c> for <paramref name="eventName"/>.</summary>
    internal static bool Emits(string body, string eventName)
    {
        List<XsToken> tokens = Lexer.Read(body, "<events>");
        for (int k = 0; k + 2 < tokens.Count; k++)
            if (tokens[k].Is("emit") && tokens[k + 1].IsWord && tokens[k + 1].Text == eventName && tokens[k + 2].Is("("))
                return true;
        return false;
    }

    /// <summary><paramref name="ir"/> with a generated sort step after every system for each event anyone consumes.</summary>
    internal static SpineIr Prepare(SpineIr ir)
    {
        if (ir.Events.Count == 0)
            return ir;
        List<SpineDoll1System> systems = [.. ir.Doll1Systems];
        foreach (SpineEvent ev in ir.Events)
        {
            bool consumed = ir.Doll1Systems.Any(s => s.Domain is EventDomain domain && domain.Type == ev.Name);
            if (!consumed || systems.Any(s => s.Name == SortStep(ev.Name)))
                continue;
            systems.Add(new SpineDoll1System(SortStep(ev.Name), IsPublic: false, new GroupsDomain("1", SortThreads.ToString()),
                [], [], [], null, null, null, $"{SortFn(ev.Name)}(_tid.x);", [], [], 0, "spine-events"));
        }
        return ir with { Doll1Systems = systems };
    }

    /// <summary>The ordering edges events add: every emitter before the event's sort step, the sort step before every consumer.</summary>
    internal static List<(string From, string To)> Edges(SpineIr ir)
    {
        List<(string From, string To)> edges = [];
        foreach (SpineEvent ev in ir.Events)
        {
            bool consumed = ir.Doll1Systems.Any(s => s.Domain is EventDomain domain && domain.Type == ev.Name);
            if (!consumed)
                continue;
            string sort = SortStep(ev.Name);
            foreach (SpineDoll1System sys in ir.Doll1Systems)
            {
                if (sys.Name == sort)
                    continue;
                if (Emits(sys.BodyText, ev.Name))
                    edges.Add((sys.Name, sort));
            }
            foreach (SpineDoll1System sys in ir.Doll1Systems)
                if (sys.Domain is EventDomain domain && domain.Type == ev.Name)
                    edges.Add((sort, sys.Name));
        }
        return edges;
    }

    /// <summary>The event streams' helpers in the shared header: accessors, emit, sorted getter and sort step; empty without events.</summary>
    internal static string Header(SpineSlots slots)
    {
        if (slots.Events.Count == 0)
            return "";
        var sb = new StringBuilder(2048);
        sb.AppendLine("// The sort key: the emitting system's program index, its thread index, its emit number (low 20 bits) and round (high 12).");
        sb.AppendLine("struct _SpineEventKey { uint system; uint thread; uint emit; uint index; };");
        sb.AppendLine("""
            bool _spineEventBefore(_SpineEventKey a, _SpineEventKey b)
            {
                if (a.system != b.system) return a.system < b.system;
                if (a.thread != b.thread) return a.thread < b.thread;
                uint ae = a.emit & 0xFFFFFu, be = b.emit & 0xFFFFFu;
                if (ae != be) return ae < be;
                if (a.emit != b.emit) return a.emit < b.emit;
                return a.index < b.index;
            }
            """);
        for (int ordinal = 0; ordinal < slots.Events.Count; ordinal++)
        {
            SpineEventSlot ev = slots.Events[ordinal];
            string n = ev.Name;
            sb.AppendLine($"{n}* {DataFn(n)}() {{ {SpineAbi.SlotAddr(ev.BdaSlot)} return ({n}*)_a; }}");
            sb.AppendLine($"_SpineEventKey* {OrderFn(n)}() {{ {SpineAbi.SlotAddr(ev.OrderBdaSlot)} return (_SpineEventKey*)_a; }}");
            sb.AppendLine($"uint* {CountPtrFn(n)}() {{ {SpineAbi.SlotAddr(ev.CountBdaSlot)} return (uint*)_a; }}");
            sb.AppendLine($"uint {CountFn(n)}() {{ return min(*{CountPtrFn(n)}(), {ev.Capacity}u); }}");
            sb.AppendLine($$"""
                void {{EmitFn(n)}}({{n}} ev, uint system, uint thread, uint emit)
                {
                    uint i;
                    InterlockedAdd(*{{CountPtrFn(n)}}(), 1u, i);
                    if (i >= {{ev.Capacity}}u) { _spineFail(SPINE_ERR_EVENTS, ({{ordinal}}u << 16u) | min(i + 1u, 0xFFFFu)); return; }
                    {{DataFn(n)}}()[i] = ev;
                    _SpineEventKey k;
                    k.system = system; k.thread = thread; k.emit = (min(_spineRound, 4095u) << 20u) | (emit & 0xFFFFFu); k.index = i;
                    {{OrderFn(n)}}()[i] = k;
                }
                {{n}} {{GetFn(n)}}(uint i) { return {{DataFn(n)}}()[{{OrderFn(n)}}()[i].index]; }
                void {{SortFn(n)}}(uint t)
                {
                    uint n = {{CountFn(n)}}();
                    _SpineEventKey* buf = {{OrderFn(n)}}();
                    uint size = 1u;
                    while (size < n) size <<= 1u;
                    _SpineEventKey sentinel = { 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu };
                    for (uint i = n + t; i < size; i += {{SortThreads}}u) buf[i] = sentinel;
                    DeviceMemoryBarrierWithGroupSync();
                    for (uint k = 2u; k <= size; k <<= 1u)
                    {
                        for (uint j = k >> 1u; j > 0u; j >>= 1u)
                        {
                            for (uint i = t; i < size; i += {{SortThreads}}u)
                            {
                                uint l = i ^ j;
                                if (l <= i) continue;
                                _SpineEventKey x = buf[i], y = buf[l];
                                bool rising = (i & k) == 0u;
                                if (_spineEventBefore(y, x) == rising) { buf[i] = y; buf[l] = x; }
                            }
                            DeviceMemoryBarrierWithGroupSync();
                        }
                    }
                }
                """);
        }
        return sb.ToString();
    }
}
