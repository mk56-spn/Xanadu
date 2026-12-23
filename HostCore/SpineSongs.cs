using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Serialisation.Simfiles;

namespace Xanadu.Host;

/// <summary>
/// Loads the player's StepMania songs for a world that uses <c>engine.songs</c>. Requests arrive through an outbox, the files
/// are read on a background task, and all rows of a result are written in the same frame. Requests are numbered, and the
/// state holds the number of the last one completed, so a world restored from a snapshot repeats its request.
/// </summary>
internal sealed class SpineSongs
{
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Request(uint List, uint Open, uint KeyLo, uint KeyHi, uint Chart);

    /// <summary>The number of the last completed request of each kind, and whether the last chart was found, with its offset.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct State(uint Listed, uint Opened, uint Found, float Offset);

    /// <summary>A song: its key, where its title, artist and pack are in the text, and its charts' rows.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct SongRow(uint KeyLo, uint KeyHi, TextAt Title, TextAt Artist, TextAt Pack, uint Charts, uint ChartCount);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct TextAt(uint At, uint Count);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct ChartRow(uint Song, uint Index, uint Difficulty, uint Meter);

    private static readonly OutboxId<Request> RequestOutbox = new("songsRequest");
    private static readonly InboxId<State> StateInbox = new("songsState");
    private static readonly InboxId<SongRow> Songs = new("songRows");
    private static readonly InboxId<ChartRow> Charts = new("chartRows");
    private static readonly InboxId<uint> Text = new("songText");
    private static readonly InboxId<SimNote> Notes = new("noteRows");
    private static readonly InboxId<SimSegment> Segments = new("segmentRows");

    /// <summary>The songs of the last listing, by key.</summary>
    private Dictionary<(uint, uint), string> _names = [];
    private Task<Action<IGpuBridge>>? _reading;
    private State _state;
    private long _from;

    /// <summary>The timing of the chart opened last; null before one was.</summary>
    private SimTiming? _timing;

    /// <summary>The music's beat in <paramref name="frame"/>, by the open chart's timing, else the frame's own; null while no music plays.</summary>
    public float? Beat(SpineFrame frame) => frame.Input.Music.Playing == 0 ? null : _timing?.BeatAt(frame.Input.Music.Seconds) ?? frame.Beat;

    /// <summary>Reads the world's request and writes finished results. Call it before frame <paramref name="frame"/> (<paramref name="run"/> in the stage's count) is recorded.</summary>
    public void Update(IGpuBridge bridge, uint frame, long run)
    {
        // Read before any early return: that is what has the outbox copied back.
        ReadOnlySpan<Request> requests = bridge.ReadOutbox(RequestOutbox);
        if (frame == 0)
            (_state, _reading, _from, _timing) = (default, null, run, null);
        if (requests.IsEmpty || bridge.OutboxFrame < _from)
            return;
        Request request = requests[0];
        if (_reading is null && request.List != _state.Listed)
            _reading = Task.Run(() => List(request.List));
        else if (_reading is null && request.Open != _state.Opened)
            _reading = Task.Run(() => Open(request));
        else if (_reading is { IsCompleted: true } read)
        {
            _reading = null;
            read.GetAwaiter().GetResult()(bridge);
        }

        bridge.WriteInbox(StateInbox, 1)[0] = _state;
    }

    private Action<IGpuBridge> List(uint request)
    {
        IReadOnlyList<SimSong> songs = Read();
        List<uint> text = [];
        TextAt Add(string value)
        {
            int at = text.Count;
            text.AddRange(value.EnumerateRunes().Select(rune => (uint)rune.Value));
            return new TextAt((uint)at, (uint)(text.Count - at));
        }

        List<SongRow> rows = [];
        List<ChartRow> charts = [];
        foreach (SimSong song in songs)
        {
            (uint lo, uint hi) = SongKeys.Of(song.Key);
            rows.Add(new SongRow(lo, hi, Add(song.Title), Add(song.Artist), Add(song.Pack), (uint)charts.Count, (uint)song.Charts.Count));
            charts.AddRange(song.Charts.Select((chart, index) => new ChartRow((uint)rows.Count - 1, (uint)index, (uint)chart.Difficulty, (uint)Math.Max(0, chart.Meter))));
        }

        return bridge =>
        {
            Send(bridge, Songs, rows);
            Send(bridge, Charts, charts);
            Send(bridge, Text, text);
            _state = _state with { Listed = request };
        };
    }

    private Action<IGpuBridge> Open(Request request)
    {
        if (!_names.ContainsKey((request.KeyLo, request.KeyHi)))
            Read();
        SimSongPlay? play = _names.TryGetValue((request.KeyLo, request.KeyHi), out string? name) ? SimSongs.Store?.Open(name, (int)request.Chart) : null;
        if (play is null)
            Console.WriteLine($"[SpineSongs] no chart {request.Chart} of song {name ?? $"{request.KeyLo:X8}{request.KeyHi:X8}"}");
        else
            SongKeys.Open(name!, play.AudioFile);
        foreach (string problem in play?.Problems ?? [])
            Console.WriteLine($"[SpineSongs] {name}: {problem}");
        return bridge =>
        {
            Send(bridge, Notes, play?.Notes ?? []);
            Send(bridge, Segments, play?.Timing.Segments ?? []);
            _timing = play?.Timing;
            _state = _state with { Opened = request.Open, Found = play is null ? 0u : 1u, Offset = play?.Timing.Offset ?? 0f };
        };
    }

    private IReadOnlyList<SimSong> Read()
    {
        (IReadOnlyList<SimSong> songs, IReadOnlyList<string> problems) = SimSongs.Store?.List() ?? ([], []);
        foreach (string problem in problems)
            Console.WriteLine($"[SpineSongs] {problem}");
        _names = songs.ToDictionary(song => SongKeys.Of(song.Key), song => song.Key);
        return songs;
    }

    private static void Send<T>(IGpuBridge bridge, InboxId<T> inbox, IReadOnlyList<T> rows) where T : unmanaged
    {
        Span<T> into = bridge.WriteInbox(inbox, rows.Count);
        for (int i = 0; i < rows.Count; i++)
            into[i] = rows[i];
    }
}
