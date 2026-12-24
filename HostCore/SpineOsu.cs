using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Xanadu.Audio;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Serialisation.Osu;

namespace Xanadu.Host;

/// <summary>
/// Loads the player's osu! maps for a world that uses <c>engine.osu</c>, as <see cref="SpineSongs"/> does StepMania's: requests arrive
/// through an outbox, the files are read on a background task, and all of a result goes in with one frame. A map's rows fill the module's
/// buffer pools whole.
/// </summary>
internal sealed class SpineOsu
{
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Request(uint List, uint Open, uint KeyLo, uint KeyHi);

    /// <summary>The number of the last completed request of each kind, and whether the last map was found.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct State(uint Listed, uint Opened, uint Found);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct TextAt(uint At, uint Count);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct MapRow(uint KeyLo, uint KeyHi, TextAt Title, TextAt Artist, TextAt Version, TextAt Creator, uint Objects, float Seconds);

    /// <summary>How many rows of each kind the map opened last has, and what it says once.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Info(uint Objects, uint Curves, uint Hits, uint Combo, uint Kiai, uint Breaks, uint Colours, float Radius, float Letterbox, float CircleSize, float ApproachRate);

    /// <summary>The most maps a list holds, as <c>engine.osu</c>'s inbox does.</summary>
    private const int MostMaps = 256;

    private static readonly OutboxId<Request> RequestOutbox = new("osuRequest");
    private static readonly InboxId<State> StateInbox = new("osuState");
    private static readonly InboxId<MapRow> Maps = new("osuMaps");
    private static readonly InboxId<uint> Text = new("osuText");
    private static readonly InboxId<Info> InfoInbox = new("osuInfo");
    private static readonly InboxId<Vector4> Colours = new("osuColours");

    /// <summary>A finished request: what puts it in a frame, and for an opened map the request's number and the sounds made for it.</summary>
    private sealed record Result(Action<IGpuBridge> Deliver, uint? Open = null, SoundBank? Bank = null);

    private Dictionary<(uint, uint), string> _names = [];
    private Task<Result>? _reading;
    private State _state;
    private long _from;

    /// <summary>Reads the world's request and writes finished results. Call it before frame <paramref name="frame"/> (<paramref name="run"/> in the stage's count) is recorded. <paramref name="sounds"/> takes an opened map's sounds.</summary>
    public void Update(IGpuBridge bridge, uint frame, long run, Func<IReadOnlyList<string>, SoundBank> bank, Action<SoundBank> load)
    {
        // Read before any early return: that is what has the outbox copied back.
        ReadOnlySpan<Request> requests = bridge.ReadOutbox(RequestOutbox);
        if (frame == 0)
            (_state, _reading, _from) = (default, null, run);
        if (requests.IsEmpty || bridge.OutboxFrame < _from)
            return;
        Request request = requests[0];
        if (_reading is { IsCompleted: true } read)
        {
            _reading = null;
            Result result = read.GetAwaiter().GetResult();
            // The world has asked for another map since: the one it still plays reads the pools until that arrives.
            if (result.Open is { } open && open != request.Open)
                result.Bank?.Dispose();
            else
                result.Deliver(bridge);
        }

        if (_reading is null && request.List != _state.Listed)
            _reading = Task.Run(() => List(request.List));
        else if (_reading is null && request.Open != _state.Opened)
            _reading = Task.Run(() => Open(request, bank, load));

        bridge.WriteInbox(StateInbox, 1)[0] = _state;
    }

    private Result List(uint request)
    {
        List<uint> text = [];
        MapRow[] rows = [.. Read().Take(MostMaps).Select(map =>
        {
            (uint lo, uint hi) = SongKeys.Of(map.Key);
            return new MapRow(lo, hi, Add(map.Title), Add(map.Artist), Add(map.Version), Add(map.Creator), (uint)map.Objects, map.Seconds);
        })];
        return new Result(bridge =>
        {
            Send(bridge, Maps, rows);
            Send(bridge, Text, CollectionsMarshal.AsSpan(text));
            _state = _state with { Listed = request };
        });

        TextAt Add(string value)
        {
            int at = text.Count;
            text.AddRange(value.EnumerateRunes().Take(64).Select(rune => (uint)rune.Value));
            return new TextAt((uint)at, (uint)(text.Count - at));
        }
    }

    private Result Open(Request request, Func<IReadOnlyList<string>, SoundBank> bankOf, Action<SoundBank> load)
    {
        (uint, uint) key = (request.KeyLo, request.KeyHi);
        if (!_names.ContainsKey(key))
            Read();
        if (!_names.TryGetValue(key, out string? name) || Play(name) is not { } play)
        {
            Console.WriteLine($"[SpineOsu] no map {name ?? $"{request.KeyLo:X8}{request.KeyHi:X8}"}");
            return new Result(_ => _state = _state with { Opened = request.Open, Found = 0 }, request.Open);
        }

        SongKeys.Open(name, play.AudioFile);
        OsuMap map = play.Map;
        var bank = bankOf([.. play.SoundFiles]);
        bank.Prepare();
        Console.WriteLine($"[SpineOsu] {name}: {map.Objects.Length} objects, {map.Curves.Length} curve points, {map.Hits.Length} hit sounds of {map.Sounds.Count} samples");
        return new Result(bridge =>
        {
            Fill<OsuObject>(bridge, "osuObjects", map.Objects);
            Fill<Vector2>(bridge, "osuCurves", map.Curves);
            Fill<OsuHit>(bridge, "osuHits", map.Hits);
            Fill<float>(bridge, "osuCombo", map.Combo);
            Fill<OsuKiai>(bridge, "osuKiai", map.Kiai);
            Fill<OsuBreak>(bridge, "osuBreaks", map.Breaks);
            Send(bridge, Colours, [map.Border, .. map.Colours]);
            bridge.WriteInbox(InfoInbox, 1)[0] = new Info((uint)map.Objects.Length, (uint)map.Curves.Length, (uint)map.Hits.Length, (uint)map.Combo.Length,
                (uint)map.Kiai.Length, (uint)map.Breaks.Length, (uint)map.Colours.Count, map.Radius, map.Letterbox ? 1f : 0f, map.CircleSize, map.ApproachRate);
            load(bank);
            _state = _state with { Opened = request.Open, Found = 1 };
        }, request.Open, bank);
    }

    /// <summary>A map from the store; null, with the reason printed, when its file can't be read.</summary>
    private static OsuPlay? Play(string name)
    {
        try
        {
            return OsuMaps.Store?.Open(name);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[SpineOsu] {name}: {exception.Message}");
            return null;
        }
    }

    private IReadOnlyList<OsuListed> Read()
    {
        (IReadOnlyList<OsuListed> maps, IReadOnlyList<string> problems) = OsuMaps.Store?.List() ?? ([], []);
        foreach (string problem in problems)
            Console.WriteLine($"[SpineOsu] {problem}");
        _names = maps.ToDictionary(map => SongKeys.Of(map.Key), map => map.Key);
        return maps;
    }

    private static void Send<T>(IGpuBridge bridge, InboxId<T> inbox, ReadOnlySpan<T> rows) where T : unmanaged => rows.CopyTo(bridge.WriteInbox(inbox, rows.Length));

    private static void Fill<T>(IGpuBridge bridge, string pool, ReadOnlySpan<T> rows) where T : unmanaged => bridge.SetBuffer(pool, MemoryMarshal.AsBytes(rows));
}
