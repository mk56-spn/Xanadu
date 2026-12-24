using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// What a frame did, counted on the GPU for the IDE's TIMELINE, in the IDE's builds only, as the pick is
/// (<see cref="SpinePick"/>): a game build has neither the counters nor the steps. Playback adds each spawn and delete to a
/// counter of its prefab, and the frame's last steps write one row of counts (<see cref="SpineTimelineRow"/>) and the times
/// the events sent by <c>cmd.EmitAfter</c> are due (<see cref="SpineTimelineWaiting"/>). However much a frame does, the host
/// reads back the same <see cref="Words"/> words. An outbox only comes back for the newest finished frame, so it holds the
/// rows of the last <see cref="Rows"/> frames.
/// </summary>
public static class SpineTimeline
{
    /// <summary>The outbox the host reads.</summary>
    public const string Outbox = "spineTimeline";

    /// <summary>The scalar the host sets before every frame: a number that grows by one a frame, or 0 to leave the frame out.</summary>
    public const string Run = "spineTimelineRun";

    /// <summary>The frames whose rows the outbox holds.</summary>
    public const int Rows = 16;

    /// <summary>The event types, and the prefabs, that are counted by name. What else spawns or goes is in the last prefab's count.</summary>
    public const int MostEvents = 64, MostPrefabs = 64, Other = MostPrefabs - 1;

    /// <summary>The sounds of a frame that are named; the rest are only counted.</summary>
    public const int MostSounds = 8;

    /// <summary>The event types whose waiting events are read, and the bins each has: 1/16 s wide from now on, the last for all later.</summary>
    public const int MostWaiting = 8, Bins = 128, BinsASecond = 16;

    private const string FrameStep = "spine_timeline_frame", WaitStep = "spine_timeline_wait_", Label = "spine-timeline";

    /// <summary>The words' layout: the newest frame's number, then from <see cref="Head"/> on a row a frame, with its counts at these places.</summary>
    public const int Head = 8, SoundsAt = 8, EventsAt = SoundsAt + MostSounds, SpawnedAt = EventsAt + MostEvents, DeletedAt = SpawnedAt + MostPrefabs,
        RowWords = DeletedAt + MostPrefabs;

    private const int CountsAt = Head + Rows * RowWords, BinsAt = CountsAt + 2 * MostPrefabs;

    /// <summary>The outbox's length: 22 KB.</summary>
    public const int Words = BinsAt + MostWaiting * Bins * 2;

    private const string Waits = "_spineLater_";

    /// <summary>Whether <paramref name="name"/> is the timeline's scalar or outbox, not the author's.</summary>
    public static bool Owns(string name) => name is Run or Outbox;

    /// <summary>Whether <paramref name="step"/> is one of the timeline's steps.</summary>
    public static bool IsStep(string step) => step.StartsWith("spine_timeline_", StringComparison.Ordinal);

    /// <summary>Whether <paramref name="plan"/> counts (the IDE's builds).</summary>
    public static bool In(SpinePlan plan) => plan.Outboxes.Any(o => o.Name == Outbox);

    /// <summary><paramref name="ir"/> with the outbox, the scalar and the steps, last of the frame.</summary>
    internal static SpineIr Prepare(SpineIr ir)
    {
        if (ir.Outboxes.Any(o => o.Name == Outbox))
            return ir;
        List<SpineDoll1System> systems = [.. ir.Doll1Systems, Step(FrameStep, new GroupsDomain("1", "256"), [], "_spineTimelineFrame(_tid.x);")];
        foreach (string held in ir.Components.Select(c => c.Name).Where(IsWaiting).Take(MostWaiting))
            systems.Add(Step($"{WaitStep}{held}", new EntityDomain("_e", [new Column(Access.In, held, "_later")], [], [], null), [FrameStep],
                $"_spineTimelineWait_{held}(_later.due);"));
        return ir with
        {
            Uniforms = [.. ir.Uniforms, new SpineUniform(Run, "uint", "")],
            Outboxes = [.. ir.Outboxes, new SpineOutbox(Outbox, "uint", Words.ToString(CultureInfo.InvariantCulture), false)],
            Doll1Systems = systems,
        };
    }

    private static SpineDoll1System Step(string name, Domain domain, IReadOnlyList<string> after, string body) =>
        new(name, IsPublic: false, domain, after, null, body, [], [], 0, Label);

    /// <summary>The prefabs counted by name, the game's before the libraries'.</summary>
    public static IReadOnlyList<SpinePrefabSlot> Prefabs(IReadOnlyList<SpinePrefabSlot> prefabs) =>
        [.. prefabs.OrderBy(p => XSlang.EngineModules.Has(p.Module)).ThenBy(p => p.Number).Take(Other)];

    /// <summary>The game's own events that something reads. An event nothing reads is never sent, so it can't be counted.</summary>
    public static IReadOnlyList<SpineEventSlot> Events(IEnumerable<SpineEventSlot> events) =>
        [.. events.Where(e => e.Change is null && e.Consumed && !XSlang.EngineModules.Has(e.Module)).OrderBy(e => e.CountBdaSlot).Take(MostEvents)];

    /// <summary>The components events wait in, in the order of their bins.</summary>
    private static IReadOnlyList<SpineComponentSlot> Waiting(IEnumerable<SpineComponentSlot> components) =>
        [.. components.Where(c => IsWaiting(c.Name)).OrderBy(c => c.Kind).Take(MostWaiting)];

    private static bool IsWaiting(string component) => component.StartsWith(Waits, StringComparison.Ordinal);

    /// <summary>Counts a spawn (<paramref name="counts"/> 0) or a delete (1) of the archetype <paramref name="arch"/>, inside playback; empty in a plan without the timeline.</summary>
    private static string Count(SpineSlots slots, string when, string arch, int counts) => !In(slots) ? ""
        : $"    if ({when}_spineStep != 0x{SpineChangeEvents.SuppressedStep:X8}u) _spineTimelineCount({arch}, {CountsAt + counts * MostPrefabs}u);\n";

    internal static string CountSpawn(SpineSlots slots) => Count(slots, "!alive && ", "t", 0);

    internal static string CountDelete(SpineSlots slots) => Count(slots, "", "old", 1);

    private static bool In(SpineSlots slots) => slots.Outboxes.Any(o => o.Name == Outbox);

    /// <summary>The steps' bodies, in the plan module; empty in a plan without the timeline.</summary>
    internal static string Header(SpineSlots slots, SpineTables tables)
    {
        if (!In(slots))
            return "";
        // Each prefab's counter by its number: its own, or its nearest base's that has one. None (0) has the last.
        List<SpinePrefabSlot> counted = [.. Prefabs(slots.Prefabs)];
        int Counter(uint number) => SpinePrefabSlot.Chain(slots.Prefabs, number).Select(p => counted.IndexOf(p)).FirstOrDefault(k => k >= 0, Other);
        IReadOnlyList<SpineEventSlot> events = Events(slots.Events);
        IReadOnlyList<SpineComponentSlot> waiting = Waiting(slots.Components);
        tables.Add("TimelinePrefabs", Enumerable.Range(0, slots.Prefabs.Count + 1).Select(n => $"{Counter((uint)n)}u"));
        tables.Add("TimelineEvents", events.Select(e => $"{e.CountBdaSlot}u"));
        tables.Number("_spineTimelineEventCount", events.Count);
        List<int> waits = [.. slots.Components.Where(c => IsWaiting(c.Name)).Select(c => c.Kind)];
        tables.Add("TimelineWaits", waits.Select(k => $"{k}u"));
        tables.Number("_spineTimelineWaitCount", waits.Count);
        // Where row[3] to row[6] and the sounds' numbers are read: an outbox's slot and a word of it (slot 0: a silent game), then a cue's words and a command's.
        tables.Add("TimelineSounds", slots.Outboxes.Any(o => o.Name == "soundCues")
            ? [.. Sound("soundCount"), .. Sound("musicSeq"), .. Sound("musicCmd", "op"), .. Sound("musicCmd", "sound"), .. Sound("soundCues", "sound"),
                Words("soundCues"), Words("musicCmd")]
            : Enumerable.Repeat("0u", 12), 2);
        string Words(string outbox) => $"{SpineAbi.SizeOf(slots.Outboxes.First(o => o.Name == outbox).Type)} / 4u";
        string[] Sound(string outbox, string? field = null)
        {
            SpineOutboxSlot o = slots.Outboxes.First(o => o.Name == outbox);
            return [$"{o.BdaSlot}u", field is null ? "0u" : SpineTables.FieldAt(o.Type, field) + " / 4u"];
        }
        var sb = new StringBuilder();
        // An event waits on an entity, which isn't the game's.
        sb.AppendLine($$"""
            void _spineTimelineCount(uint arch, uint at)
            {
                for (uint k = 0u; k < _spineTimelineWaitCount; k++) if (_spineArchHas(arch, _spineTimelineWaits()[k])) return;
                uint was;
                InterlockedAdd(_spineOutbox_{{Outbox}}()[at + _spineTimelinePrefabs()[_spineArch(arch)[SPINE_A_KEY + SPINE_KEY_PREFAB]]], 1u, was);
            }
            uint* _spineTimelineSlot(uint slot) { {{SpineAbi.SlotAt("slot")}} return (uint*)_a; }
            uint _spineTimelineSound(uint k, uint at) { uint2 from = _spineTimelineSounds()[k]; return from.x == 0u ? 0u : _spineTimelineSlot(from.x)[at + from.y]; }
            void _spineTimelineFrame(uint thread)
            {
                uint* o = _spineOutbox_{{Outbox}}();
                uint* row = o + {{Head}}u + ({{Run}} % {{Rows}}u) * {{RowWords}}u;
                bool takes = {{Run}} != 0u;
                if (takes && thread == 0u)
                {
                    o[0] = {{Run}};
                    row[0] = {{Run}}; row[1] = frameIndex; row[2] = asuint(time);
                    // The cues and the commands are rings: this frame's cues are from soundCount[1] on, and the last command is before musicSeq.
                    row[3] = _spineTimelineSound(0u, 0u) - _spineTimelineSound(0u, 1u); row[4] = _spineTimelineSound(1u, 0u);
                    uint last = (row[4] + 7u) % 8u * _spineTimelineSounds()[5].y;
                    row[5] = _spineTimelineSound(2u, last); row[6] = _spineTimelineSound(3u, last);
                }
                if (takes && thread < {{MostSounds}}u) row[{{SoundsAt}}u + thread] = _spineTimelineSound(4u, (_spineTimelineSound(0u, 1u) + thread) % 256u * _spineTimelineSounds()[5].x);
                if (takes && thread < {{MostEvents}}u) row[{{EventsAt}}u + thread] = thread < _spineTimelineEventCount ? _spineTimelineSlot(_spineTimelineEvents()[thread])[0] : 0u;
                if (thread < {{2 * MostPrefabs}}u)
                {
                    if (takes) row[{{SpawnedAt}}u + thread] = o[{{CountsAt}}u + thread];
                    o[{{CountsAt}}u + thread] = 0u;
                }
                for (uint b = thread; b < {{MostWaiting * Bins}}u; b += 256u) { o[{{BinsAt}}u + b * 2u] = 0u; o[{{BinsAt}}u + b * 2u + 1u] = 0xFFFFFFFFu; }
            }
            """);
        for (int k = 0; k < waiting.Count; k++)
        {
            tables.Number($"_spineTimelineBins_{waiting[k].Name}", k * Bins);
            sb.AppendLine($$"""
                void _spineTimelineWait_{{waiting[k].Name}}(float due)
                {
                    uint was, bin = _spineTimelineBins_{{waiting[k].Name}} + min(uint(max(due - time, 0.0) * {{BinsASecond}}.0), {{Bins - 1}}u);
                    uint* o = _spineOutbox_{{Outbox}}() + {{BinsAt}}u + bin * 2u;
                    InterlockedAdd(o[0], 1u, was);
                    InterlockedMin(o[1], asuint(max(due, 0.0)), was);
                }
                """);
        }
        return sb.ToString();
    }

    /// <summary>The newest frame's number in an outbox's words, 0 before any.</summary>
    public static uint Newest(ReadOnlySpan<uint> words) => words.Length < Words ? 0u : words[0];

    /// <summary>The row of frame number <paramref name="run"/>; null when another has taken its place or it never came.</summary>
    public static SpineTimelineRow? Row(ReadOnlySpan<uint> words, uint run)
    {
        if (run == 0 || words.Length < Words)
            return null;
        ReadOnlySpan<uint> row = words.Slice(Head + (int)(run % Rows) * RowWords, RowWords);
        return row[0] != run ? null : new SpineTimelineRow(row[1], BitConverter.UInt32BitsToSingle(row[2]), row[3], row.Slice(SoundsAt, MostSounds).ToArray(),
            row[4], row[5], row[6], row.Slice(EventsAt, MostEvents).ToArray(), row.Slice(SpawnedAt, MostPrefabs).ToArray(), row.Slice(DeletedAt, MostPrefabs).ToArray());
    }

    /// <summary>The events waiting as the newest frame ended, soonest first: a group for each bin of 1/16 s that has some.</summary>
    public static List<SpineTimelineWaiting> ReadWaiting(SpinePlan plan, ReadOnlySpan<uint> words)
    {
        List<SpineTimelineWaiting> found = [];
        if (words.Length < Words)
            return found;
        IReadOnlyList<SpineComponentSlot> waiting = Waiting(plan.Components);
        IReadOnlyList<SpineEventSlot> events = Events(plan.Events);
        for (int k = 0; k < waiting.Count; k++)
        {
            // The component is named by the event's module and name: the longest name that fits its end is the event's.
            int type = Enumerable.Range(0, events.Count).Where(e => waiting[k].Name.EndsWith($"_{events[e].Name}", StringComparison.Ordinal))
                .OrderByDescending(e => events[e].Name.Length).FirstOrDefault(-1);
            if (type < 0)
                continue;
            for (int b = 0; b < Bins; b++)
                if (words[BinsAt + (k * Bins + b) * 2] is > 0 and var count)
                    found.Add(new SpineTimelineWaiting(type, count, BitConverter.UInt32BitsToSingle(words[BinsAt + (k * Bins + b) * 2 + 1])));
        }
        found.Sort((a, b) => a.Due.CompareTo(b.Due));
        return found;
    }
}

/// <summary>
/// What one frame did. <paramref name="Sounds"/> holds the first of its <paramref name="SoundCount"/> sounds, by their places
/// in the plan's list. <paramref name="MusicCommands"/> counts the music commands since the world began; the last one is
/// <paramref name="MusicOp"/>, on <paramref name="MusicSound"/>. The counts are in the order of
/// <see cref="SpineTimeline.Events"/> and <see cref="SpineTimeline.Prefabs"/>.
/// </summary>
public sealed record SpineTimelineRow(uint Frame, float Time, uint SoundCount, uint[] Sounds, uint MusicCommands, uint MusicOp, uint MusicSound,
    uint[] Events, uint[] Spawned, uint[] Deleted);

/// <summary><paramref name="Count"/> events of the type at <paramref name="Event"/> in <see cref="SpineTimeline.Events"/>, the first due at <paramref name="Due"/> in game time.</summary>
public readonly record struct SpineTimelineWaiting(int Event, uint Count, float Due);
