using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using NUnit.Framework;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Host;
using Xanadu.Serialisation.Simfiles;

namespace Xanadu.Tests.Simfiles;

/// <summary>Requests for songs and charts: the rows arrive in the same frame as the request's number.</summary>
[TestFixture, NonParallelizable, FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class SpineSongsTests
{
    private sealed class Two : ISimSongs
    {
        public (IReadOnlyList<SimSong> Songs, IReadOnlyList<string> Problems) List() => (
        [
            new SimSong("p/a", "p", "Aé", "", "me", [new SimSongChart(SimDifficulty.Easy, 3, ""), new SimSongChart(SimDifficulty.Hard, 9, "")]),
            new SimSong("p/b", "p", "B", "", "", [new SimSongChart(SimDifficulty.Medium, 5, "")]),
        ], []);

        public SimSongPlay? Open(string key, int chart) => chart > 1 ? null : new SimSongPlay($"/music/{key}.ogg",
            new SimTiming(-0.5f, [new SimSegment(0, SimSegmentKind.Bpm, 120f)]), [new SimNote(48, 2, SimNoteKind.Hold, 96)], []);
    }

    private readonly GpuBridgeChannel _bridge = new();
    private readonly SpineSongs _songs = new();
    private long _run;

    [SetUp]
    public void Use() => SimSongs.Use(new Two());

    [TearDown]
    public void Drop() => SimSongs.Use(null);

    /// <summary>The frames it takes until rows of <paramref name="inbox"/> go in while the world sends <paramref name="request"/>.</summary>
    private Dictionary<string, byte[]> Until(string inbox, SpineSongs.Request request)
    {
        for (int tries = 0; tries < 500; tries++)
        {
            Dictionary<string, byte[]> sent = Frame(request);
            if (sent.ContainsKey(inbox))
                return sent;
            Thread.Sleep(2);
        }

        throw new TimeoutException($"{inbox} never arrived");
    }

    private Dictionary<string, byte[]> Frame(SpineSongs.Request request)
    {
        _bridge.ReadOutbox(new OutboxId<SpineSongs.Request>("songsRequest"));
        _bridge.PublishOutbox("songsRequest", MemoryMarshal.AsBytes<SpineSongs.Request>([request]), 1);
        _bridge.PublishFrame(_run);
        _songs.Update(_bridge, (uint)_run, _run);
        _run++;
        return _bridge.TakeStagedInboxes().ToDictionary(inbox => inbox.Name, inbox => inbox.Bytes.ToArray());
    }

    private static T[] Rows<T>(Dictionary<string, byte[]> sent, string inbox) where T : unmanaged => MemoryMarshal.Cast<byte, T>(sent[inbox]).ToArray();

    [Test]
    public void AListingArrivesInOneFrameWithItsRequestNumber()
    {
        Dictionary<string, byte[]> sent = Until("songRows", new SpineSongs.Request(1, 0, 0, 0, 0));
        SpineSongs.SongRow[] songs = Rows<SpineSongs.SongRow>(sent, "songRows");
        uint[] text = Rows<uint>(sent, "songText");
        Assert.That(songs.Select(s => (s.KeyLo, s.KeyHi)), Is.EqualTo(new[] { SongKeys.Of("p/a"), SongKeys.Of("p/b") }));
        Assert.That(text.Skip((int)songs[0].Title.At).Take((int)songs[0].Title.Count), Is.EqualTo(new uint[] { 'A', 'é' }));
        Assert.That(Rows<SpineSongs.ChartRow>(sent, "chartRows"), Is.EqualTo(new SpineSongs.ChartRow[] { new(0, 0, (uint)SimDifficulty.Easy, 3), new(0, 1, (uint)SimDifficulty.Hard, 9), new(1, 0, (uint)SimDifficulty.Medium, 5) }));
        Assert.That((songs[1].Charts, songs[1].ChartCount), Is.EqualTo((2u, 1u)));
        Assert.That(Rows<SpineSongs.State>(sent, "songsState")[0].Listed, Is.EqualTo(1u));
        Assert.That(Frame(new SpineSongs.Request(1, 0, 0, 0, 0)).ContainsKey("songRows"), Is.False, "the rows go in once");
    }

    [Test]
    public void AChartArrivesAndItsSongCanBePlayed()
    {
        (uint lo, uint hi) = SongKeys.Of("p/b");
        Dictionary<string, byte[]> sent = Until("noteRows", new SpineSongs.Request(0, 1, lo, hi, 0));
        Assert.That(Rows<SimNote>(sent, "noteRows"), Is.EqualTo(new SimNote[] { new(48, 2, SimNoteKind.Hold, 96) }));
        Assert.That(Rows<SimSegment>(sent, "segmentRows"), Is.EqualTo(new SimSegment[] { new(0, SimSegmentKind.Bpm, 120f) }));
        Assert.That(Rows<SpineSongs.State>(sent, "songsState")[0], Is.EqualTo(new SpineSongs.State(0, 1, 1, -0.5f)));
        Assert.That(SongKeys.File(lo, hi), Is.EqualTo("/music/p/b.ogg"));
    }

    [Test]
    public void AMissingChartIsReportedAsNotFound()
    {
        (uint lo, uint hi) = SongKeys.Of("p/a");
        for (int tries = 0; tries < 500; tries++)
        {
            SpineSongs.State state = Rows<SpineSongs.State>(Frame(new SpineSongs.Request(0, 1, lo, hi, 7)), "songsState")[0];
            if (state.Opened == 1u)
            {
                Assert.That(state.Found, Is.Zero);
                return;
            }

            Thread.Sleep(2);
        }

        Assert.Fail("the request was never completed");
    }
}
