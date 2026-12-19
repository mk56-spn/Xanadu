using System;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Singletons built as a prefab and an entity's events on the GPU (Docs/xslang/frame-lists.md §9 step 4): the one entity
/// is there before any <c>Start</c>, its fields read and written from one thread and many; each entity finds exactly its
/// own events, in the order they were sent.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class FrameWorldGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Singletons = """
        component Place { uint order; uint hits; uint seen[2]; }
        component Lane { uint index; }
        tag Shown;
        prefab Sprite { Place(7u); }
        singleton Field : Sprite { Shown; }
        singleton Probe { uint first; uint order; uint hits; uint seen; uint fields; uint sprites; uint others; uint child; uint gated; }

        void Start() { See(); Make(); }
        void Frame(Field f)
        {
            Write();
            if (f.order == 9u) Gated();
            Hit();
            Find(); Others(); Sprites(); Read();
        }

        void See(Field f, Probe p) { p.first = f.order; }
        [Threads(50)] void Make(uint i, Field f) { Entity e = cmd.Spawn(Lane(i)); cmd.AddChild(f, e); }
        void Write(Field f) { f.order = 9u; f.hits = 0u; }
        void Gated(Probe p) { p.gated++; }
        void Hit(in Lane l, Field f) { f.hits++; f.seen[l.index & 1u] += l.index; }
        void Find(Entity e, Field, Probe p) { p.fields++; p.child += childCount(e); }
        void Others(in Lane l, !Field, Probe p) { p.others++; }
        void Sprites(Sprite s, Probe p) { p.sprites += s.order; }
        void Read(Field f, Probe p) { p.order = f.order; p.hits = f.hits; p.seen = f.seen[0] * 10000u + f.seen[1]; }
        """;

    [Test]
    public void ASingletonBuiltAsAPrefabIsOneEntity()
    {
        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("singletons.xs", Singletons)]), frames: 2);
        Assert.That(probe[..9], Is.EqualTo(new uint[] { 7, 9, 50, 2u * 600u * 10000u + 2u * 625u, 2, 2u * 9u, 100, 100, 2 }));
    }

    // 60 lanes, every third sending itself 35 presses: 700 rows, not a power of two, so the grouping sorts past its end;
    // each press's time says whose it is and in what order it was sent.
    private const string Events = """
        component Lane { uint index; uint got; uint sum; uint ordered; }
        tag Dead;
        event Press[1000] { Entity lane; uint time; }
        event Lift { Entity lane; }
        singleton Game { uint frame; uint lanes[60]; }
        singleton Probe { uint systems; uint got; uint wrong; uint unordered; uint both; uint onlyLift; uint stream; uint none; }

        void Start() { Make(); }
        void Frame(Game g)
        {
            Tick(); Keep();
            if (g.frame != 2u) { Send(); SendLifts(); }
            Take(); Both(); Stream();
            if (g.frame == 3u) { Kill(); None(); }
        }

        [Threads(60)] void Make(uint i) { cmd.Spawn(Lane(i, 0u, 0u, 0u)); }
        void Tick(Game g) { g.frame++; }
        void Keep(Entity e, in Lane l) { cmd.Add(e, Lane(l.index, 0u, 0u, 0u)); }
        void Send(Entity e, in Lane l) { if (l.index % 3u == 0u) for (uint k = 0u; k < 35u; k++) cmd.Emit(Press(e, l.index * 100u + k)); }
        void SendLifts(Entity e, in Lane l) { if (l.index < 2u) cmd.Emit(Lift(e)); }

        void Take(Entity e, in Lane l, Press[] presses, Probe p)
        {
            p.systems++;
            p.got += presses.count;
            for (uint i = 0u; i < presses.count; i++)
            {
                if (presses[i].time / 100u != l.index) p.wrong++;
                if (i > 0u && presses[i].time <= presses[i - 1u].time) p.unordered++;
            }
        }
        void Both(Entity e, Lane l, Press[] presses, Lift[] lifts, Probe p) { p.both++; if (presses.count == 0u) p.onlyLift += lifts.count; }
        void Stream(Press press, Probe p) { p.stream++; }
        void Kill(Entity e, in Lane l) { cmd.Delete(e); }
        void None(Entity e, in Lane l, Press[] presses, Probe p) { p.none++; }
        """;

    [Test]
    public void EachEntityFindsItsOwnEventsInOrder()
    {
        // Frames 1 and 3 send, frame 2 sends nothing.
        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("events.xs", Events)]), frames: 3);
        Assert.That(probe[0], Is.EqualTo(40u), "it runs on the 20 lanes pressed, in two frames");
        Assert.That(probe[1], Is.EqualTo(1400u), "every press, once");
        Assert.That((probe[2], probe[3]), Is.EqualTo((0u, 0u)), "only its own, in the order sent");
        Assert.That((probe[4], probe[5]), Is.EqualTo((42u, 2u)), "with two arrays, an entity with either");
        Assert.That(probe[6], Is.EqualTo(1400u), "the stream itself is as it was");
        Assert.That(probe[7], Is.EqualTo(0u), "no entity, no events");
    }

    [Test]
    public void GroupingCostsNoDispatch()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("events.xs", Events)]);
        Assert.That(plan.Doll1Steps.Count(s => s.Name.Contains("Press", StringComparison.Ordinal)), Is.EqualTo(1), "the stream's sort, and nothing else");
    }
}
