using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Serialisation.Simfiles;

namespace Xanadu.Host;

/// <summary>
/// The player's StepMania songs for a world that uses <c>engine.songs</c>: what it asks for comes back with its outbox, is
/// read from disk off the frame, and goes in as rows, all in one frame. The world counts its asks, and each answer says
/// which ask it is for, so a world put back to before one asks again.
/// </summary>
internal sealed class SpineSongs
{
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Ask(uint List, uint Open, uint KeyLo, uint KeyHi, uint Chart);

    /// <summary>The last ask of each kind answered, and how the last chart opened: whether it was there, and its offset.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct State(uint Listed, uint Opened, uint Found, float Offset);

    /// <summary>A song: its key, where its title, artist and pack are in the text, and its charts' rows.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct SongRow(uint KeyLo, uint KeyHi, TextAt Title, TextAt Artist, TextAt Pack, uint Charts, uint ChartCount);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct TextAt(uint At, uint Count);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct ChartRow(uint Song, uint Index, uint Difficulty, uint Meter);

    private static readonly OutboxId<Ask> Asks = new("songsAsk");
    private static readonly InboxId<State> Now = new("songsNow");
    private static readonly InboxId<SongRow> Songs = new("songRows");
    private static readonly InboxId<ChartRow> Charts = new("chartRows");
    private static readonly InboxId<uint> Text = new("songText");
    private static readonly InboxId<SimNote> Notes = new("noteRows");
    private static readonly InboxId<SimSegment> Segments = new("segmentRows");

    /// <summary>The songs of the last listing, by key.</summary>
    private Dictionary<(uint, uint), string> _names = [];
    private Task<Action<IGpuBridge>>? _reading;
    private State _now;
    private long _from;

    /// <summary>Takes in what the world asks and sends what has been read, before frame <paramref name="frame"/>, the stage's run <paramref name="run"/>, is recorded.</summary>
    public void Answer(IGpuBridge bridge, uint frame, long run)
    {
        // Read before any early return: that is what has the outbox copied back.
        ReadOnlySpan<Ask> asks = bridge.ReadOutbox(Asks);
        if (frame == 0)
            (_now, _reading, _from) = (default, null, run);
        if (asks.IsEmpty || bridge.OutboxFrame < _from)
            return;
        Ask ask = asks[0];
        if (_reading is null && ask.List != _now.Listed)
            _reading = Task.Run(() => List(ask.List));
        else if (_reading is null && ask.Open != _now.Opened)
            _reading = Task.Run(() => Open(ask));
        else if (_reading is { IsCompleted: true } read)
        {
            _reading = null;
            read.GetAwaiter().GetResult()(bridge);
        }

        bridge.WriteInbox(Now, 1)[0] = _now;
    }

    private Action<IGpuBridge> List(uint ask)
    {
        IReadOnlyList<SimSong> songs = Read();
        List<uint> text = [];
        TextAt Add(string words)
        {
            int at = text.Count;
            text.AddRange(words.EnumerateRunes().Select(rune => (uint)rune.Value));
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
            _now = _now with { Listed = ask };
        };
    }

    private Action<IGpuBridge> Open(Ask ask)
    {
        if (!_names.ContainsKey((ask.KeyLo, ask.KeyHi)))
            Read();
        SimSongPlay? play = _names.TryGetValue((ask.KeyLo, ask.KeyHi), out string? name) ? SimSongs.Store?.Open(name, (int)ask.Chart) : null;
        if (play is null)
            Console.WriteLine($"[SpineSongs] no chart {ask.Chart} of song {name ?? $"{ask.KeyLo:X8}{ask.KeyHi:X8}"}");
        else
            SongKeys.Open(name!, play.AudioFile);
        foreach (string problem in play?.Problems ?? [])
            Console.WriteLine($"[SpineSongs] {name}: {problem}");
        return bridge =>
        {
            Send(bridge, Notes, play?.Notes ?? []);
            Send(bridge, Segments, play?.Timing.Segments ?? []);
            _now = _now with { Opened = ask.Open, Found = play is null ? 0u : 1u, Offset = play?.Timing.Offset ?? 0f };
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
