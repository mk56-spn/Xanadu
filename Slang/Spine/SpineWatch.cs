using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>Where a watched value is (<see cref="SpineWatch"/>): a buffer's row, an entity's component, or the component of a singleton's entity.</summary>
public enum SpineWatchPlace : uint
{
    Buffer = 0,
    Component = 1,
    SingletonEntity = 2,
}

/// <summary>What a value is compared as.</summary>
public enum SpineWatchType : uint
{
    Uint = 0,
    Int = 1,
    Float = 2,
}

/// <summary>What a watch records: every change of the value, or each time a comparison goes from false to true.</summary>
public enum SpineWatchTest : uint
{
    Changed = 0,
    Equal = 1,
    NotEqual = 2,
    Less = 3,
    LessEqual = 4,
    Greater = 5,
    GreaterEqual = 6,
}

/// <summary>What the watched entity had when it was sampled.</summary>
public enum SpineWatchState : uint
{
    /// <summary>No such entity: not made yet, or deleted.</summary>
    NoEntity = 0,
    /// <summary>The entity lives without the component.</summary>
    NoComponent = 1,
    Present = 2,
}

/// <summary>A place in a run: a tape frame, and the steps of it that have run (0: none, n: up to the plan's nth).</summary>
public readonly record struct SpineMoment(int Frame, int Steps) : IComparable<SpineMoment>
{
    public static readonly SpineMoment Start = new(0, 0), End = new(int.MaxValue, 0);
    public int CompareTo(SpineMoment other) => Frame != other.Frame ? Frame.CompareTo(other.Frame) : Steps.CompareTo(other.Steps);
}

/// <summary>A value to watch: <paramref name="Slot"/> is a buffer's BDA slot, <paramref name="Kind"/> a component's kind, in bytes from its row's start.</summary>
public sealed record SpineWatchTarget(SpineWatchPlace Place, int Slot, int Kind, uint Entity, uint Revision, SpineFieldSlot Field)
{
    public SpineWatchType Type => !Field.Whole ? SpineWatchType.Float : Field.Signed ? SpineWatchType.Int : SpineWatchType.Uint;
}

/// <summary>A watch as a frame is sent it: number, what and which test, and the moments it counts, both ends left out.</summary>
public sealed record SpineWatchRequest(uint Number, SpineWatchTarget Target, SpineWatchTest Test, uint Literal, SpineMoment After, SpineMoment Before, bool FirstOnly);

/// <summary>
/// One record: the frame and steps after which the value was seen changed, what it was and became, and the rows the stream
/// its step handles held when the step ran (null: the step handles none, or more than one), with the row itself when it held one.
/// </summary>
public sealed record SpineWatchRow(SpineMoment At, SpineWatchState OldState, SpineWatchState NewState, uint[] Old, uint[] New, uint? Events, uint[]? Event);

/// <summary>
/// What a watch has seen: the last moment sampled, whether the test was true at the first counted sample and at how many,
/// the last value, the records in all and the newest <see cref="SpineWatch.MostRows"/> of them, oldest first.
/// </summary>
public sealed record SpineWatchReport(SpineMoment Last, SpineWatchState State, uint[] Value, bool TrueAtStart, long TrueSamples, long Total, IReadOnlyList<SpineWatchRow> Rows);

/// <summary>
/// One value watched through a frame's steps, for the IDE's FIND and HISTORY (Docs/xslang/spine.md §12.5), in the IDE's builds
/// only. A frame sent a request (<see cref="Words"/>, in <see cref="Inbox"/>) samples the value before its first step and after
/// each one, played back (<c>SpineSteps</c>): the sample that differs names the step that wrote it. The GPU compares and keeps
/// the records in <see cref="Outbox"/>, over frames, until a request of another number starts again; a frame sent none samples
/// nothing.
/// </summary>
public static class SpineWatch
{
    public const string Inbox = "spineWatchIn", Outbox = "spineWatchOut", Step = "spine_watch";

    /// <summary>The records the GPU keeps, the newest, and the words of an event's row that come with one.</summary>
    public const int MostRows = 128, EventWords = 12;

    /// <summary>The most 4-byte words of a value.</summary>
    public const int MostValueWords = 4;

    private const int PlacesAt = 17, Streams = 128, Head = 32, CountsAt = Head, RowsAt = CountsAt + Streams, RowWords = 14 + EventWords, OutWords = RowsAt + MostRows * RowWords;

    /// <summary>A step's word: 0 when no single stream's rows can be named for it, else its stream's ordinal + 1, and its row's words from bit 16.</summary>
    private const int StreamBits = 16;

    /// <summary>A record's event word when no count is known.</summary>
    private const uint UnknownEvents = 0xFFFFFFFF;

    internal static SpineIr Prepare(SpineIr ir) => ir.Inboxes.Any(i => i.Name == Inbox) ? ir : ir with
    {
        Inboxes = [.. ir.Inboxes, new SpineInbox(Inbox, "uint", null)],
        Outboxes = [.. ir.Outboxes, new SpineOutbox(Outbox, "uint", OutWords.ToString(), false)],
        Doll1Systems = [.. ir.Doll1Systems, new SpineDoll1System(Step, IsPublic: false, new OnceDomain(), [], [], [], null, null, null, "_spineWatchSample();", [], [], 0, "spine-watch")],
    };

    /// <summary>Whether <paramref name="step"/> is the sampling step, which <c>SpineSteps</c> runs between the others and never in its place.</summary>
    public static bool IsStep(string step) => step == Step;

    /// <summary>Whether <paramref name="name"/> is one of the watch's channels, not the author's.</summary>
    public static bool Owns(string name) => name is Inbox or Outbox;

    /// <summary>Whether <paramref name="plan"/> can watch values (the IDE's builds).</summary>
    public static bool In(SpinePlan plan) => plan.Inboxes.Any(i => i.Name == Inbox);

    /// <summary>The step's code, in the plan module (it reads every event's slots); empty in a plan without it.</summary>
    internal static string Header(SpineSlots slots)
    {
        if (!slots.Inboxes.Any(i => i.Name == Inbox))
            return "";
        SpineEventSlot[] events = [.. slots.Events.Take(Streams)];
        string Slots(Func<SpineEventSlot, int> slot) => events.Length == 0 ? "0u" : string.Join(", ", events.Select(e => $"{slot(e)}u"));
        return $$"""
        static const uint _spineWatchCounts[{{Math.Max(events.Length, 1)}}] = { {{Slots(e => e.CountBdaSlot)}} };
        static const uint _spineWatchRows[{{Math.Max(events.Length, 1)}}] = { {{Slots(e => e.BdaSlot)}} };
        uint* _spineWatchSlot(uint slot) { {{SpineAbi.SlotAt("slot")}} return (uint*)_a; }
        bool _spineWatchLater(uint af, uint ap, uint bf, uint bp) { return af > bf || (af == bf && ap > bp); }
        bool _spineWatchTrue(uint test, uint type, uint a, uint b)
        {
            bool equal = type == 2u ? asfloat(a) == asfloat(b) : a == b;
            bool less = type == 2u ? asfloat(a) < asfloat(b) : type == 1u ? int(a) < int(b) : a < b;
            bool greater = type == 2u ? asfloat(a) > asfloat(b) : type == 1u ? int(a) > int(b) : a > b;
            switch (test)
            {
                case 1u: return equal;
                case 2u: return !equal;
                case 3u: return less;
                case 4u: return less || equal;
                case 5u: return greater;
                case 6u: return greater || equal;
                default: return false;
            }
        }
        // o: 0 number, 1 samples, 2 last frame, 3 last place, 4 truth, 5 state, 6 records, 7 true at the first counted sample,
        // 8 counted samples it was true at, 9 samples counted, 12-15 the value; then each stream's rows as of the last sample.
        void _spineWatchSample()
        {
            if (_spineCount_{{Inbox}}() < {{PlacesAt}}u) return;
            uint* q = _spineInbox_{{Inbox}}();
            uint* o = _spineOutbox_{{Outbox}}();
            uint place = _spineRound, frame = q[1], words = min(q[7], {{MostValueWords}}u);
            if (o[0] != q[0])
            {
                for (uint k = 0u; k < {{RowsAt}}u; k++) o[k] = 0u;
                o[0] = q[0];
            }

            uint state = {{(uint)SpineWatchState.Present}}u;
            uint* from = nullptr;
            if (q[2] == {{(uint)SpineWatchPlace.Buffer}}u)
                from = _spineWatchSlot(q[3]);
            else
            {
                uint id = q[4], rev = q[5];
                if (q[2] == {{(uint)SpineWatchPlace.SingletonEntity}}u) { uint* handle = _spineWatchSlot(q[16]); id = handle[0]; rev = handle[1]; }
                if (!_spineAlive(id) || _spineNodes()[id].rev != rev) state = {{(uint)SpineWatchState.NoEntity}}u;
                else if (!_spineArchHas(_spineNodes()[id].arch, q[3])) state = {{(uint)SpineWatchState.NoComponent}}u;
                else from = (uint*)_spineRowAt(id, q[3], _spineStrides[q[3]]);
            }
            uint now[4] = { 0u, 0u, 0u, 0u };
            if (state == {{(uint)SpineWatchState.Present}}u)
                for (uint w = 0u; w < words; w++) now[w] = from[q[6] + w];

            bool truth = q[8] != 0u && state == {{(uint)SpineWatchState.Present}}u && _spineWatchTrue(q[8], q[9], now[0], q[10]);
            bool counts = _spineWatchLater(frame, place, q[11], q[12]) && _spineWatchLater(q[13], q[14], frame, place);
            bool changed = state != o[5] || now[0] != o[12] || now[1] != o[13] || now[2] != o[14] || now[3] != o[15];
            bool hit = o[1] != 0u && (q[8] == 0u ? changed : truth && o[4] == 0u);
            if (counts)
            {
                if (o[9]++ == 0u) o[7] = truth ? 1u : 0u;
                if (truth) o[8]++;
            }
            if (hit && counts && (q[15] == 0u || o[6] == 0u))
            {
                uint* r = o + {{RowsAt}}u + (o[6]++ % {{MostRows}}u) * {{RowWords}}u;
                r[0] = frame; r[1] = place; r[2] = o[5]; r[3] = state;
                for (uint w = 0u; w < 4u; w++) { r[4u + w] = o[12u + w]; r[8u + w] = now[w]; }
                // The rows its step's stream held as the step ran: as of the sample before it.
                uint of = place == 0u ? 0u : q[{{PlacesAt - 1}}u + place], stream = of & 0xFFFFu;
                r[12] = stream; r[13] = stream == 0u ? {{UnknownEvents}}u : o[{{CountsAt - 1}}u + stream];
                if (stream != 0u && r[13] == 1u)
                {
                    uint* row = _spineWatchSlot(_spineWatchRows[stream - 1u]);
                    for (uint w = 0u; w < (of >> {{StreamBits}}u); w++) r[14u + w] = row[w];
                }
            }
            for (uint e = 0u; e < {{events.Length}}u; e++)
            {
                uint* c = _spineWatchSlot(_spineWatchCounts[e]);
                o[{{CountsAt}}u + e] = min(c[0], c[1]);
            }
            o[1]++; o[2] = frame; o[3] = place; o[4] = truth ? 1u : 0u; o[5] = state;
            for (uint w = 0u; w < 4u; w++) o[12u + w] = now[w];
        }

        """;
    }

    /// <summary>
    /// The inbox words that watch tape frame <paramref name="frame"/> as <paramref name="request"/> says.
    /// <paramref name="streams"/> is <see cref="StreamsOf"/>, the same for every frame of a plan.
    /// </summary>
    public static void Words(SpineWatchRequest request, int frame, uint[] streams, Span<uint> to)
    {
        SpineWatchTarget target = request.Target;
        ReadOnlySpan<uint> head =
        [
            request.Number, (uint)frame, (uint)target.Place, (uint)(target.Place == SpineWatchPlace.Buffer ? target.Slot : target.Kind), target.Entity, target.Revision,
            (uint)target.Field.Offset / 4, (uint)target.Field.Size / 4, (uint)request.Test, (uint)target.Type, request.Literal,
            (uint)request.After.Frame, (uint)request.After.Steps, (uint)request.Before.Frame, (uint)request.Before.Steps, request.FirstOnly ? 1u : 0u, (uint)target.Slot,
        ];
        head.CopyTo(to);
        streams.CopyTo(to[PlacesAt..]);
    }

    /// <summary>How many words <see cref="Words"/> writes for a plan of <paramref name="streams"/>.</summary>
    public static int WordCount(uint[] streams) => PlacesAt + streams.Length;

    /// <summary>
    /// For each step, which stream's rows a record names: its own, when the step handles exactly one and sends none of the
    /// same type (its count, taken before the step, is then what the step ran over).
    /// </summary>
    public static uint[] StreamsOf(SpinePlan plan) => [.. plan.Doll1Steps.Select(step => Handled(plan, step.Name) is [{ } only] && only < Streams
        ? (uint)(only + 1) | (uint)Math.Min(plan.Events[only].Stride / 4, EventWords) << StreamBits : 0u)];

    /// <summary>The streams a step handles, as places in <see cref="SpinePlan.Events"/>.</summary>
    public static int[] Handled(SpinePlan plan, string step) => plan.Uses.GetValueOrDefault(step) is { } uses
        ? [.. Enumerable.Range(0, plan.Events.Count).Where(e => uses.Reads.Contains(plan.Events[e].Name))] : [];

    /// <summary>What the outbox's <paramref name="o"/> says of request <paramref name="number"/>; null while it answers another, or nothing was sampled.</summary>
    public static SpineWatchReport? Read(ReadOnlySpan<uint> o, uint number)
    {
        if (o.Length < OutWords || o[0] != number || o[1] == 0)
            return null;
        uint total = o[6];
        var rows = new List<SpineWatchRow>();
        for (uint k = total > MostRows ? total - MostRows : 0; k < total; k++)
        {
            ReadOnlySpan<uint> r = o.Slice(RowsAt + (int)(k % MostRows) * RowWords, RowWords);
            uint? events = r[13] == UnknownEvents ? null : r[13];
            rows.Add(new SpineWatchRow(new((int)r[0], (int)r[1]), (SpineWatchState)r[2], (SpineWatchState)r[3], r.Slice(4, 4).ToArray(), r.Slice(8, 4).ToArray(),
                events, events == 1 ? r.Slice(14, EventWords).ToArray() : null));
        }
        return new SpineWatchReport(new((int)o[2], (int)o[3]), (SpineWatchState)o[5], o.Slice(12, 4).ToArray(), o[7] != 0, o[8], total, rows);
    }
}
