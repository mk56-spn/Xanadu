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
/// that thread's emit number, all under the round of a <c>FixedStep</c> it came from); between the last emitter and the first consumer a generated sort step orders the stream
/// by that key, so consumers see the same order every run. The CPU never learns a stream's count.
/// </summary>
public static class SpineEvents
{
    /// <summary>The rows a frame an event holds without a capacity written (<c>event Hit { … }</c>).</summary>
    public const int DefaultCapacity = SpineEvent.DefaultCapacity;

    /// <summary>The most rows a stream grows to: a request for room says which stream above <see cref="RequestBits"/> bits of rows.</summary>
    public const int MaxCapacity = 1 << (RequestBits - 1);

    public const int RequestBits = 20;

    /// <summary>The bytes of a stream's counts: rows, capacity, where a step's own begin, a step's room, rows lost for want of room.</summary>
    public const int CountBytes = 32;

    /// <summary>Threads of one event's sort step (one workgroup).</summary>
    public const int SortThreads = 1024;

    /// <summary>The generated sort step's name starts this way (starts <c>xanadu</c>: hidden from the graph).</summary>
    internal const string SortPrefix = "xanaduEventSort_";

    /// <summary>The generated sort step's name for <paramref name="name"/>.</summary>
    /// <param name="inStep">Whether it is the sort a <c>FixedStep</c>'s own readers follow: a stream read both in steps and in <c>Frame</c> has one of each.</param>
    public static string SortStep(string name, bool inStep = false) => SortPrefix + name + (inStep ? "__step" : "");

    internal static string EmitFn(string name) => $"_spineEventEmit_{name}";
    /// <summary>The playback's emit helper: the order key's emit field is the full 32-bit <c>order</c> (a relation key).</summary>
    internal static string EmitKeyFn(string name) => $"_spineEventEmitKey_{name}";
    internal static string CountFn(string name) => $"_spineEventCount_{name}";
    internal static string CountPtrFn(string name) => $"_spineEventCountPtr_{name}";
    internal static string DataFn(string name) => $"_spineEvent_{name}";
    internal static string OrderFn(string name) => $"_spineEventOrder_{name}";
    internal static string GetFn(string name) => $"_spineEventGet_{name}";
    internal static string RoomFn(string name) => $"_spineEventRoom_{name}";
    private static string LostFn(string name) => $"_spineEventLost_{name}";
    internal static string AheadFn(string name) => $"_spineEventAhead_{name}";
    internal static string SortFn(string name) => $"_spineEventSort_{name}";

    /// <summary>Whether <paramref name="body"/> holds <c>emit Event(…)</c> for <paramref name="eventName"/>.</summary>
    internal static bool Emits(string body, string eventName)
    {
        List<XsToken> tokens = Lexer.Read(body, "<events>");
        for (int k = 0; k + 2 < tokens.Count; k++)
            if (tokens[k].Is("emit") && tokens[k + 1].IsWord && tokens[k + 1].Text == eventName && tokens[k + 2].Is("("))
                return true;
        return false;
    }

    /// <summary>
    /// <paramref name="ir"/> with a generated sort step for every event stream anyone consumes (declared events and the
    /// built-in structural-change streams alike).
    /// </summary>
    internal static SpineIr Prepare(SpineIr ir)
    {
        List<SpineDoll1System> systems = [.. ir.Doll1Systems];
        void AddSort(string identifier, Func<SpineDoll1System, bool> consumes, string? group = null)
        {
            foreach (bool inStep in (bool[])[true, false])
                if (ir.Doll1Systems.Any(s => s.InStep == inStep && consumes(s)))
                    AddSortIn(identifier, group, inStep);
        }
        void AddSortIn(string identifier, string? group, bool inStep)
        {
            string name = SortStep(identifier, inStep);
            if (systems.Any(s => s.Name == name))
                return;
            systems.Add(new SpineDoll1System(name, IsPublic: false, new GroupsDomain("1", SortThreads.ToString()),
                [], [], [], null, null, null, $"{SortFn(identifier)}(_tid.x);{(group is null ? "" : $" {group}(_tid.x);")}", [], [], 0, "spine-events") { InStep = inStep });
        }
        foreach (SpineEvent ev in ir.Events)
            AddSort(ev.Name, s => s.Consumes(ev.Name), ev.Group);
        foreach (SpineChangeStream stream in SpineChangeEvents.Streams(ir))
            AddSort(stream.Code, s => Consumes(s, stream));
        return systems.Count == ir.Doll1Systems.Count ? ir : ir with { Doll1Systems = systems };
    }

    /// <summary>
    /// The ordering edges events add: every emitter before the stream's sort step, the sort step before every consumer.
    /// A playback that can raise a built-in stream counts as an emitter of it.
    /// </summary>
    internal static List<(string From, string To)> Edges(SpineIr ir)
    {
        List<(string From, string To)> edges = [];
        // A step's sort follows what runs before or in the steps, the frame's follows everything; each comes before its own readers.
        void Around(string identifier, Func<SpineDoll1System, bool> consumes, Func<SpineDoll1System, bool> emits)
        {
            foreach (bool inStep in (bool[])[true, false])
            {
                string sort = SortStep(identifier, inStep);
                if (!ir.Doll1Systems.Any(s => s.Name == sort))
                    continue;
                foreach (SpineDoll1System sys in ir.Doll1Systems.Where(s => !s.Name.StartsWith(SortPrefix + identifier, StringComparison.Ordinal)))
                {
                    if ((!inStep || sys.InStep || sys.Start is not null) && emits(sys))
                        edges.Add((sys.Name, sort));
                    if (sys.InStep == inStep && consumes(sys))
                        edges.Add((sort, sys.Name));
                }
            }
        }
        foreach (SpineEvent ev in ir.Events)
        {
            Around(ev.Name, s => s.Consumes(ev.Name), s => Emits(s.BodyText, ev.Name) || s.EventsSent.Contains(ev.Name));
        }
        IReadOnlyList<SpineChangeStream> streams = SpineChangeEvents.Streams(ir);
        if (streams.Count == 0)
            return edges;
        IReadOnlyDictionary<string, SpineEffects> effects = SpineChangeEvents.Effects(ir);
        foreach (SpineChangeStream stream in streams)
        {
            Around(stream.Code, s => Consumes(s, stream), s => effects.TryGetValue(s.Name, out SpineEffects? can) && can.CanRaise(stream));
        }
        return edges;
    }

    private static bool Consumes(SpineDoll1System system, SpineChangeStream stream) =>
        system.Domain is ChangeEventDomain domain && domain.Kind == stream.Kind && domain.Subject == stream.Subject;

    /// <summary>A built-in change stream's row type, beside its subject's declaration; empty for a declared event.</summary>
    internal static string Struct(SpineEventSlot evt, SpineSlots slots)
    {
        if (evt.Change is not { } change)
            return "";
        if (change == ChangeEventKind.Removed && evt.SubjectKind is { } kind && kind < slots.Components.Count
            && slots.Components[(int)kind] is { } component)
            return $"struct {evt.RowType} {{ Entity entity; {component.Name} old; }};";
        if (change is ChangeEventKind.RelationAdded or ChangeEventKind.RelationRemoved
            && evt.SubjectKind is { } ordinal && ordinal < slots.Relations.Count
            && slots.Relations[(int)ordinal] is { } relation)
            return $"struct {evt.RowType} {{ Entity entity; {relation.KeyType} key; {relation.Name} "
                + (change == ChangeEventKind.RelationRemoved ? "old" : "value") + "; };";
        return $"struct {evt.RowType} {{ Entity entity; }};";
    }

    /// <summary>The sort key every stream's order is kept by, in the runtime module.</summary>
    internal const string KeyHeader = """
        // The sort key: the emitting system's program index (low 16 bits) under the frame's phase (which of its steps), its thread index, its emit number (low 20 bits) and round (high 12).
        struct _SpineEventKey { uint system; uint thread; uint emit; uint index; };
        uint _spineEventSystem(uint system) { return (_spineFrame.phase << 16u) | (system & 0xFFFFu); }
        bool _spineEventBefore(_SpineEventKey a, _SpineEventKey b)
        {
            if (a.system != b.system) return a.system < b.system;
            if (a.thread != b.thread) return a.thread < b.thread;
            if (a.emit != b.emit) return a.emit < b.emit;
            return a.index < b.index;
        }
        // Whose emit this is, for a system's body and the helpers it calls alike: its step and thread, and how many that thread has made.
        static uint _spineEmitStep = 0u, _spineEmitThread = 0u, _spineEmits = 0u;
        void _spineEmitStart(uint step, uint thread) { _spineEmitStep = step; _spineEmitThread = thread; _spineEmits = 0u; }
        """;

    /// <summary>
    /// A stream's helpers, in the module of the unit that declares it (or its subject's): accessors, emit, sorted getter
    /// and sort step, its slots, capacity and ordinal link constants (<see cref="SpineLink"/>).
    /// </summary>
    internal static void Functions(StringBuilder sb, SpineEventSlot ev)
    {
        string n = ev.Identifier, rt = ev.RowType;
        string ordinal = SpineLink.Ordinal("e", n);
        sb.AppendLine($"{rt}* {DataFn(n)}() {{ {SpineAbi.SlotAt(SpineLink.Slot("e", n))} return ({rt}*)_a; }}");
        sb.AppendLine($"_SpineEventKey* {OrderFn(n)}() {{ {SpineAbi.SlotAt(SpineLink.Slot("eo", n))} return (_SpineEventKey*)_a; }}");
        sb.AppendLine($"uint* {CountPtrFn(n)}() {{ {SpineAbi.SlotAt(SpineLink.Slot("ec", n))} return (uint*)_a; }}");
        sb.AppendLine($"uint {CountFn(n)}() {{ uint* c = {CountPtrFn(n)}(); return min(c[0], c[1]) - c[2]; }}");
        sb.AppendLine($$"""
            /// A row there was no room for: taken off the count again, since a stream that grows while its frame is held is read after it
            /// has, and counted among the lost, for the room to ask for.
            void {{LostFn(n)}}()
            {
                uint* c = {{CountPtrFn(n)}}();
                uint lost;
                InterlockedAdd(c[0], 0xFFFFFFFFu);
                InterlockedAdd(c[4], 1u, lost);
                _spineFail(SPINE_ERR_EVENTS, ({{ordinal}} << {{RequestBits}}u) | min(c[1] + lost + 1u, {{MaxCapacity}}u));
            }
            void {{EmitFn(n)}}({{rt}} ev, uint system, uint thread, uint emit)
            {
                uint* c = {{CountPtrFn(n)}}();
                uint i;
                InterlockedAdd(c[0], 1u, i);
                if (i >= c[1]) { {{LostFn(n)}}(); return; }
                {{DataFn(n)}}()[i] = ev;
                _SpineEventKey k;
                k.system = _spineEventSystem(system); k.thread = thread; k.emit = (min(_spineRound, 4095u) << 20u) | (emit & 0xFFFFFu); k.index = i;
                {{OrderFn(n)}}()[i] = k;
            }
            void {{EmitKeyFn(n)}}({{rt}} ev, uint system, uint thread, uint order)
            {
                uint* c = {{CountPtrFn(n)}}();
                uint i;
                InterlockedAdd(c[0], 1u, i);
                if (i >= c[1]) { {{LostFn(n)}}(); return; }
                {{DataFn(n)}}()[i] = ev;
                _SpineEventKey k;
                k.system = _spineEventSystem(system); k.thread = thread; k.emit = order; k.index = i;
                {{OrderFn(n)}}()[i] = k;
            }
            {{rt}} {{GetFn(n)}}(uint i) { return {{DataFn(n)}}()[{{OrderFn(n)}}()[{{CountPtrFn(n)}}()[2] + i].index]; }
            /// Before a step's thread does anything: whether the stream has room for the `most` rows the step may send, or for all it can
            /// ever hold; else the world is held and the step runs once it has. The step's first thread writes down how many rows
            /// there were (c[3], under the step's `ticket`), so every thread is told the same however far the others are.
            bool {{RoomFn(n)}}(uint ticket, uint most)
            {
                uint* c = {{CountPtrFn(n)}}();
                uint was = c[3], had = min(c[0], c[1]), now;
                if ((was >> 20u) != ticket)
                {
                    InterlockedCompareExchange(c[3], was, (ticket << 20u) | had, now);
                    if (now != was) had = now & 0xFFFFFu;
                }
                else had = was & 0xFFFFFu;
                uint need = min(had + most, {{MaxCapacity}}u);
                if (need <= c[1]) return true;
                _spineHold(SPINE_PB_AGAIN, SPINE_ERR_EVENTS, ({{ordinal}} << {{RequestBits}}u) | need);
                return false;
            }
            /// Asks for more room once the stream is half full, so that a step seldom has to wait for it.
            void {{AheadFn(n)}}()
            {
                uint* c = {{CountPtrFn(n)}}();
                if (c[0] > c[1] / 2u && c[1] < {{MaxCapacity}}u) _spineFail(SPINE_ERR_EVENTS, ({{ordinal}} << {{RequestBits}}u) | (c[1] + 1u));
            }
            void {{SortFn(n)}}(uint t)
            {
                uint* c = {{CountPtrFn(n)}}();
                uint n = min(c[0], c[1]);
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
}
