using System;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Singletons built as a prefab and an entity's events on the GPU (Docs/xslang/frame-lists.md §5.4): the one entity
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
        void Frame()
        {
            Write();
            if (Field.order == 9u) Gated();
            Hit();
            Find(); Others(); Sprites(); Read();
        }

        void See() { Probe.first = Field.order; }
        [Threads(50)] void Make(uint i) { Entity e = cmd.Spawn(Lane(i)); cmd.AddChild(Field, e); }
        void Write() { Field.order = 9u; Field.hits = 0u; }
        void Gated() { Probe.gated++; }
        void Hit(in Lane l) { Field.hits++; Field.seen[l.index & 1u] += l.index; }
        void Find(Entity e, Field) { Probe.fields++; Probe.child += childCount(e); }
        void Others(in Lane l, !Field) { Probe.others++; }
        void Sprites(Sprite s) { Probe.sprites += s.order; }
        void Read() { Probe.order = Field.order; Probe.hits = Field.hits; Probe.seen = Field.seen[0] * 10000u + Field.seen[1]; }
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
        void Frame()
        {
            Tick(); Keep();
            if (Game.frame != 2u) { Send(); SendLifts(); }
            Take(); Both(); Stream();
            if (Game.frame == 3u) { Kill(); None(); }
        }

        [Threads(60)] void Make(uint i) { cmd.Spawn(Lane(i, 0u, 0u, 0u)); }
        void Tick() { Game.frame++; }
        void Keep(Entity e, in Lane l) { cmd.Add(e, Lane(l.index, 0u, 0u, 0u)); }
        void Send(Entity e, in Lane l) { if (l.index % 3u == 0u) for (uint k = 0u; k < 35u; k++) cmd.Emit(Press(e, l.index * 100u + k)); }
        void SendLifts(Entity e, in Lane l) { if (l.index < 2u) cmd.Emit(Lift(e)); }

        void Take(Entity e, in Lane l, Press[] presses)
        {
            Probe.systems++;
            Probe.got += presses.count;
            for (uint i = 0u; i < presses.count; i++)
            {
                if (presses[i].time / 100u != l.index) Probe.wrong++;
                if (i > 0u && presses[i].time <= presses[i - 1u].time) Probe.unordered++;
            }
        }
        void Both(Entity e, Lane l, Press[] presses, Lift[] lifts) { Probe.both++; if (presses.count == 0u) Probe.onlyLift += lifts.count; }
        void Stream(Press press) { Probe.stream++; }
        void Kill(Entity e, in Lane l) { cmd.Delete(e); }
        void None(Entity e, in Lane l, Press[] presses) { Probe.none++; }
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

    [Test]
    public void EntityEqualityChecksIdAndGeneration()
    {
        const string src = """
            tag Marker;
            singleton Holder { Marker; }
            singleton State { uint step; Entity first; }
            singleton Probe { uint eqSelf; uint neNone; uint eqHolder; uint neRecycled; }

            void Frame() { Run(); }
            void Run()
            {
                if (State.step == 0u)
                {
                    Entity a = cmd.Spawn(Marker);
                    State.first = a;
                    if (a == a) Probe.eqSelf = 1u;
                    if (a != ENTITY_NONE) Probe.neNone = 1u;
                    Entity h = Holder;
                    if (h == Holder) Probe.eqHolder = 1u;
                }
                else if (State.step == 1u)
                {
                    cmd.Delete(State.first);
                }
                else if (State.step == 2u)
                {
                    Entity b = cmd.Spawn(Marker);
                    if (b.id == State.first.id && b != State.first) Probe.neRecycled = 1u;
                }
                State.step++;
            }
            """;

        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("eq.xs", src)]), frames: 3);
        Assert.That(probe[..4], Is.EqualTo(new uint[] { 1u, 1u, 1u, 1u }));
    }
}
