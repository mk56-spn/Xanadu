using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A frame list's <c>request</c> and <c>delivery</c> on the GPU when its world starts again, is kept or is put back from a
/// snapshot, and the surface ids its code gives. What has arrived is working memory: a world kept or put back is sent the
/// latest delivery and answer again.
/// </summary>
[TestFixture]
public sealed class RequestRestartGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    /// <summary>Asks in frame 0, and again whenever <c>again</c> goes up. The probe: the value answered, the answers, the value delivered, the deliveries.</summary>
    private const string Asking = """
        module game;
        uniform uint what;
        uniform uint again;
        request Ask { uint n; } answer { uint n; }
        delivery Told { uint n; }
        singleton Probe { uint got; uint answers; uint told; uint tellings; uint asked; }
        void Start() { Send(); }
        void Frame() { if (Probe.asked != again) Send(); if (Ask.answered) Take(); if (Told.arrived) Hear(); }
        void Send() { Ask.send(what); Probe.asked = again; }
        void Take() { Probe.got = Ask.n; Probe.answers++; }
        void Hear() { Probe.told = Told.n; Probe.tellings++; }
        """;

    private static SpinePlan Plan() => SpineBackend.CompileFrames([("game.xs", Asking)]);

    private static void Say(IGpuBridge bridge, uint what, uint again)
    {
        bridge.SetScalar("what", in what);
        bridge.SetScalar("again", in again);
    }

    /// <summary>Runs until the host is asked and has answered with the same number; what it was asked.</summary>
    private static uint? Serve(FrameProbe world)
    {
        uint? asked = null;
        for (int f = 0; f < 6; f++)
        {
            if (world.World.Bridge.TryTakeRequest("Ask", out uint seq, out uint n))
            {
                Assert.That(asked, Is.Null, "asked once");
                asked = n;
                world.World.Bridge.Answer("Ask", seq, w => w.Set("n", n));
            }
            world.Run();
        }
        return asked;
    }

    [Test]
    public void AWorldStartedAgainAsksAndIsToldAnew()
    {
        SpinePlan plan = Plan();
        FrameProbe.Play(plan, world =>
        {
            IGpuBridge bridge = world.World.Bridge;
            Say(bridge, 111, 0);
            bridge.Deliver("Told", w => w.Set("n", 7u));
            Assert.That(Serve(world), Is.EqualTo(111u));
            Assert.That(world.Run()[..4], Is.EqualTo(new uint[] { 111, 1, 7, 1 }));

            world.World.Load(plan);
            Say(bridge, 222, 0);
            Assert.That(Serve(world), Is.EqualTo(222u));
            Assert.That(world.Run()[..4], Is.EqualTo(new uint[] { 222, 1, 7, 1 }));
        });
    }

    [Test]
    public void AKeptWorldGoesOnCounting()
    {
        SpinePlan plan = Plan();
        FrameProbe.Play(plan, world =>
        {
            IGpuBridge bridge = world.World.Bridge;
            Say(bridge, 111, 0);
            bridge.Deliver("Told", w => w.Set("n", 7u));
            Serve(world);

            world.World.Load(plan, keep: true);
            Say(bridge, 111, 0);
            Assert.That(Serve(world), Is.Null);
            Say(bridge, 222, 1);
            Assert.That(Serve(world), Is.EqualTo(222u));
            uint[] seen = world.Run();
            Assert.That((seen[0], seen[2]), Is.EqualTo((222u, 7u)));
        });
    }

    [Test]
    public void ARestoredWorldAsksAgainUnderTheSameNumber()
    {
        FrameProbe.Play(Plan(), world =>
        {
            IGpuBridge bridge = world.World.Bridge;
            Say(bridge, 111, 0);
            bridge.Deliver("Told", w => w.Set("n", 7u));
            Serve(world);
            world.World.Snapshot(1);
            world.Run();
            Say(bridge, 222, 1);
            Assert.That(Serve(world), Is.EqualTo(222u));

            Assert.That(world.World.Restore(1), Is.True);
            Say(bridge, 333, 2);
            Assert.That(Serve(world), Is.EqualTo(333u));
            uint[] seen = world.Run();
            Assert.That((seen[0], seen[2]), Is.EqualTo((333u, 7u)));
        });
    }

    [Test]
    public void APoolCountedByAConstantKeepsItsSurfaceIdsToItself()
    {
        static uint[] Ids(string count) => FrameProbe.Run(SpineBackend.CompileFrames([("game.xs", $$"""
            module game;
            const uint N = 5;
            pool Surface tex[{{count}}] { size: (4, 4), format: rgba8 };
            pool Surface other[1] { size: (4, 4), format: rgba8 };
            singleton Probe { uint first; uint second; uint last; uint other; }
            void Frame() { Look(); }
            void Look() { Probe.first = tex.claim().id; Probe.second = tex.slot(1).id; Probe.last = tex.slot(4).id; Probe.other = other.claim().id; }
            """)]), 1)[..4];

        Assert.That(Ids("5"), Is.EqualTo(new uint[] { 1, 2, 5, 6 }));
        Assert.That(Ids("N"), Is.EqualTo(new uint[] { 1, 2, 5, 6 }));
    }
}
