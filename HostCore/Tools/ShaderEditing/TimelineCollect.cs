using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>Events waiting to be sent, drawn ahead of now: when they are due, their row and name (<see cref="TimelineMark.Of"/>), how many.</summary>
internal readonly record struct TimelineWait(float Due, uint What, uint Count);

/// <summary>
/// Fills the <see cref="TimelineRecord"/> of the running game: before each frame it notes what the host gives it (presses, the
/// music's beat) and numbers it, and when the GPU's counts of that number are back (<see cref="SpineTimeline"/>), some frames
/// later and never waited for, it adds the frame. The tape says when the run began again and when it took another way.
/// </summary>
internal sealed class TimelineCollect
{
    /// <summary>The rows every game has. The game's event types have the ones after, as many as fit; the last holds all others.</summary>
    public const uint InputRow = 0, SoundRow = 1, MusicRow = 2, SpawnRow = 3, DeleteRow = 4, BeatRow = 5, FirstEventRow = 6, Rows = 32;

    /// <summary>The groups of waiting events shown at most.</summary>
    public const int MostWaits = SpineTimeline.MostWaiting * SpineTimeline.Bins;

    /// <summary>Frames that may be under way; one whose counts are later than this is added without them.</summary>
    private const int MostUnderWay = 256;

    private static readonly OutboxId<uint> Counts = new(SpineTimeline.Outbox);
    private static readonly string[] PointerNames = ["left button", "middle button", "right button"];
    private static readonly string[] PadNames =
        ["pad south", "pad east", "pad west", "pad north", "pad back", "pad guide", "pad start", "pad left stick", "pad right stick",
            "pad left shoulder", "pad right shoulder", "pad up", "pad down", "pad left", "pad right"];
    private static readonly string[] MusicNames = ["", "play", "stop", "pause", "resume", "seek", "play song"];

    /// <summary>A frame given to the GPU: its number there, its place in the run, and what the host knows of it.</summary>
    private readonly record struct Sent(uint Number, uint Frame, float Time, SpinePlan Plan, SpineButtonRow[] Buttons, int? Beat);

    private readonly Queue<Sent> _sent = [];
    private readonly Dictionary<string, uint> _eventRows = [];
    private readonly List<TimelineMark> _marks = [];
    private uint _number, _read, _begun, _branched;
    private int? _lastBeat;
    private (uint Frame, uint Commands)? _music;

    public TimelineRecord Record { get; } = new();

    /// <summary>The events waiting as the newest finished frame ended, soonest first.</summary>
    public List<TimelineWait> Waits { get; private set; } = [];

    /// <summary>The event rows to show, the running plan's: each row and its name.</summary>
    public List<(uint Row, string Name)> EventRows { get; private set; } = [];

    /// <summary>Before frame <paramref name="index"/> runs on <paramref name="given"/>. A frame <paramref name="cut"/> part way through isn't counted.</summary>
    /// <param name="beat">The music's beat in it; null while none plays.</param>
    public void Send(IGpuBridge bridge, SpinePlan plan, SpineFrame given, uint index, InputTape tape, bool cut, float? beat)
    {
        if (!SpineTimeline.In(plan))
            return;
        Read(bridge);
        if (tape.Begun != _begun)
        {
            Record.Clear();
            _sent.Clear();
            // The panel hides rows by number, so they keep it over a RESET, unless other games' events fill them.
            if (_eventRows.Count > Rows - FirstEventRow)
                _eventRows.Clear();
            (_music, _lastBeat, Waits) = (null, null, []);
        }
        else if (tape.Branched != _branched)
        {
            Record.DropFrom(index);
            Sent[] kept = [.. _sent.Where(sent => sent.Frame < index)];
            _sent.Clear();
            foreach (Sent sent in kept)
                _sent.Enqueue(sent);
        }
        (_begun, _branched) = (tape.Begun, tape.Branched);

        uint number = 0;
        if (!cut)
        {
            _number = _number == uint.MaxValue ? 1u : _number + 1u;
            number = _number;
            int? whole = beat is { } b ? (int)MathF.Floor(b) : null;
            _sent.Enqueue(new Sent(number, index, given.Time, plan, given.Input.Buttons, whole != _lastBeat ? whole : null));
            _lastBeat = whole;
        }
        bridge.SetScalar(SpineTimeline.Run, in number);
    }

    /// <summary>Adds the frames whose counts are back.</summary>
    public void Read(IGpuBridge bridge)
    {
        ReadOnlySpan<uint> words = bridge.ReadOutbox(Counts);
        uint newest = SpineTimeline.Newest(words);
        while (_sent.Count > 0 && (_sent.Peek().Number <= newest || _sent.Count > MostUnderWay))
        {
            Sent sent = _sent.Dequeue();
            Add(sent, SpineTimeline.Row(words, sent.Number));
            if (sent.Number != newest || newest == _read)
                continue;
            _read = newest;
            IReadOnlyList<SpineEventSlot> events = SpineTimeline.Events(sent.Plan.Events);
            EventRows = [.. events.Select(e => (EventRow(e.Name), e.Name)).Where(e => e.Item1 < Rows - 1)];
            if (events.Count > EventRows.Count)
                EventRows.Add((Rows - 1, "Other events"));
            Waits = [.. SpineTimeline.ReadWaiting(sent.Plan, words).Take(MostWaits)
                .Select(w => new TimelineWait(w.Due, TimelineMark.Of(EventRow(events[w.Event].Name), Record.Name(events[w.Event].Name)), w.Count))];
        }
    }

    private uint EventRow(string name)
    {
        if (!_eventRows.TryGetValue(name, out uint row))
            _eventRows[name] = row = Math.Min(FirstEventRow + (uint)_eventRows.Count, Rows - 1);
        return row;
    }

    private void Add(Sent sent, SpineTimelineRow? row)
    {
        _marks.Clear();
        var hash = new HashCode();
        void Mark(uint at, string name, uint count)
        {
            if (count == 0)
                return;
            _marks.Add(new TimelineMark(sent.Frame, sent.Time, TimelineMark.Of(at, Record.Name(name)), count));
            hash.Add(at);
            hash.Add(name);
            hash.Add(count);
        }

        foreach (IGrouping<uint, SpineButtonRow> press in sent.Buttons.Where(button => button.Down != 0).GroupBy(press => press.Code))
            Mark(InputRow, PressName(press.Key), (uint)press.Count());
        if (sent.Beat is { } beat)
            _marks.Add(new TimelineMark(sent.Frame, sent.Time, TimelineMark.Of(BeatRow, (uint)Math.Max(beat, 0)), 1));
        if (row is not null)
        {
            Sounds(row, sent.Plan, Mark);
            IReadOnlyList<SpinePrefabSlot> prefabs = SpineTimeline.Prefabs(sent.Plan.Prefabs);
            string Prefab(int k) => k < prefabs.Count ? prefabs[k].Name : "other entity";
            for (int k = 0; k < SpineTimeline.MostPrefabs; k++)
            {
                Mark(SpawnRow, Prefab(k), row.Spawned[k]);
                Mark(DeleteRow, Prefab(k), row.Deleted[k]);
            }
            IReadOnlyList<SpineEventSlot> events = SpineTimeline.Events(sent.Plan.Events);
            for (int k = 0; k < events.Count; k++)
                Mark(EventRow(events[k].Name), events[k].Name, row.Events[k]);
            hash.Add(row.MusicCommands);
        }
        Record.Add(sent.Frame, sent.Time, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_marks), row is null ? 0 : (uint)hash.ToHashCode() | 1ul << 32);
    }

    private void Sounds(SpineTimelineRow row, SpinePlan plan, Action<uint, string, uint> mark)
    {
        string Sound(uint sound) => sound < plan.Sounds.Count ? Path.GetFileNameWithoutExtension(plan.Sounds[(int)sound]) : "sound";
        uint named = Math.Min(row.SoundCount, SpineTimeline.MostSounds);
        foreach (IGrouping<uint, uint> sound in row.Sounds.Take((int)named).GroupBy(sound => sound))
            mark(SoundRow, Sound(sound.Key), (uint)sound.Count());
        mark(SoundRow, "other sound", row.SoundCount - named);

        // The count only grows; a command shows by its growing since the frame before.
        uint before = _music is { } music && music.Frame + 1 == row.Frame ? music.Commands : row.Frame == 0 ? 0 : row.MusicCommands;
        if (row.MusicCommands > before && row.MusicOp < MusicNames.Length)
            mark(MusicRow, row.MusicOp == 1 ? $"play {Sound(row.MusicSound)}" : MusicNames[row.MusicOp], row.MusicCommands - before);
        _music = (row.Frame, row.MusicCommands);
    }

    /// <summary>A press's name from its code (<c>engine.input</c>): a key's SDL scancode, 512 on a pointer button, 1024 on a pad's.</summary>
    private static string PressName(uint code) => code switch
    {
        >= 1024 => code - 1024 < PadNames.Length ? PadNames[code - 1024] : $"pad {code - 1024}",
        >= 512 => code - 512 < PointerNames.Length ? PointerNames[code - 512] : $"button {code - 512}",
        _ => ((MoonWorks.Input.ScanCode)code).ToString(),
    };
}
