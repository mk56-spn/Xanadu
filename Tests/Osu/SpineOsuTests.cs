using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using NUnit.Framework;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Host;
using Xanadu.Serialisation.Osu;

namespace Xanadu.Tests.Osu;

/// <summary>A world's requests for maps: a map's rows arrive in the frame that says so.</summary>
[TestFixture, NonParallelizable, FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class SpineOsuTests
{
    private sealed class One : IOsuMaps
    {
        public (IReadOnlyList<OsuListed> Maps, IReadOnlyList<string> Problems) List() => ([new OsuListed("m/a", "Aé", "", "v", "me", 1, 2)], []);

        public OsuPlay? Open(string key) => new(OsuMapReader.Read(OsuFile.Read("[HitObjects]\n1,2,1000,1,0"u8), new HashSet<string>(), new HashSet<string>()), "/music/a.ogg", [""]);
    }

    private readonly GpuBridgeChannel _bridge = new();
    private readonly SpineOsu _osu = new();
    private long _run;

    [SetUp]
    public void Use() => OsuMaps.Use(new One());

    [TearDown]
    public void Drop() => OsuMaps.Use(null);

    private Dictionary<string, byte[]> Until(Func<SpineOsu.State, bool> done, SpineOsu.Request request)
    {
        for (int tries = 0; tries < 500; tries++)
        {
            _bridge.ReadOutbox(new OutboxId<SpineOsu.Request>("osuRequest"));
            _bridge.PublishOutbox("osuRequest", MemoryMarshal.AsBytes<SpineOsu.Request>([request]), 1);
            _bridge.PublishFrame(_run);
            _osu.Update(_bridge, (uint)_run, _run, bank => bank.Dispose());
            _run++;
            var sent = _bridge.TakeStagedInboxes().ToDictionary(inbox => inbox.Name, inbox => inbox.Bytes.ToArray());
            if (sent.TryGetValue("osuState", out byte[]? state) && done(MemoryMarshal.Read<SpineOsu.State>(state)))
                return sent;
            Thread.Sleep(2);
        }

        throw new TimeoutException("the answer never arrived");
    }

    [Test]
    public void AMapArrivesWithItsNumberAndItsSongCanBePlayed()
    {
        (uint lo, uint hi) = SongKeys.Of("m/a");
        Dictionary<string, byte[]> listed = Until(state => state.Listed == 1, new SpineOsu.Request(1, 0, 0, 0));
        Assert.That(MemoryMarshal.Cast<byte, uint>(listed["osuMaps"])[..2].ToArray(), Is.EqualTo(new[] { lo, hi }));
        Dictionary<string, byte[]> opened = Until(state => state.Opened == 1, new SpineOsu.Request(1, 1, lo, hi));
        Assert.That(MemoryMarshal.Read<SpineOsu.State>(opened["osuState"]).Found, Is.EqualTo(1u));
        Assert.That(MemoryMarshal.Read<uint>(opened["osuInfo"]), Is.EqualTo(1u));
        Assert.That(MemoryMarshal.Cast<byte, Vector4>(opened["osuColours"]).Length, Is.GreaterThan(1), "the border, then the combos");
    }

    [Test]
    public void AKeyNoMapHasIsAnsweredWithNotFound() =>
        Assert.That(MemoryMarshal.Read<SpineOsu.State>(Until(state => state.Opened == 4, new SpineOsu.Request(0, 4, 7, 7))["osuState"]).Found, Is.Zero);
}
