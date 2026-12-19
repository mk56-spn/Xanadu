using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Commands given by helpers on the GPU (Docs/xslang/frame-lists.md §5.5): made, streamed and ordered as the calling system's own.</summary>
[TestFixture, NonParallelizable]
public sealed class FrameHelperGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Source = """
        component Health { uint hp; }
        component Lane { uint index; }
        tag Hurt;
        relation Buff by key { uint key; uint left; }
        event Hit { uint place; }
        prefab Body { Health(10u); }
        singleton Game { uint frame; uint next; }
        singleton Probe { uint bodies; uint hp; uint hurt; uint buffs; uint hits; uint unordered; uint children; uint left; uint added; }

        void Frame(Game g)
        {
            Tick();
            if (g.frame == 1u) { Make(); Strike(); Added1(); Listen(); Count(); CountHurt(); Buffs(); Parents(); End(); Left(); }
        }
        void Tick(Game g) { g.frame++; }

        Entity Child(Entity parent, uint i)
        {
            Entity e = cmd.Spawn(Body,
                Lane(i));
            cmd.AddChild(parent, e);
            return e;
        }
        // Three deep, and its own commands between its callers'.
        void Wound(Entity e, uint place) { Say(place); if (place % 4u == 1u) cmd.Add(e, Hurt, Buff(1u, 2u)); else cmd.Emit(Hit(place + 1u)); cmd.Emit(Hit(place + 2u)); }
        void Say(uint place) { cmd.Emit(Hit(place)); }
        void Finish(Entity e) { cmd.Delete(e); }

        [Threads(100)] void Make(uint i) { Entity parent = cmd.Spawn(Body); Child(parent, i); Child(parent, i + 100u); }
        void Strike(Entity e, in Lane l)
        {
            uint at = l.index * 10u;
            cmd.Emit(Hit(at));
            Wound(e, at + 1u);
            cmd.Emit(Hit(at + 4u));
        }
        void Added1(Added<Hurt> a, Probe p) { p.added++; }
        void Listen(Hit h, Probe p) { p.hits++; p.unordered += h.place % 10u; }
        void Count(in Health h, Probe p) { p.bodies++; p.hp += h.hp; }
        void CountHurt(Hurt, Probe p) { p.hurt++; }
        void Buffs(in Buff b, Probe p) { p.buffs += b.left; }
        void Parents(Entity e, Body, !Lane, Probe p) { p.children += childCount(e); }
        void End(Entity e, Hurt) { Finish(e); }
        void Left(Body, Probe p) { p.left++; }
        """;

    [Test]
    public void AHelpersCommandsAreItsCallers()
    {
        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("helpers.xs", Source)]), frames: 2);
        // place = index * 10 + 1: odd multiples of ten are 3 mod 4, even ones 1 mod 4, so half are hurt and half send one more.
        Assert.That(probe[..9], Is.EqualTo(new uint[] { 300, 3000, 100, 200, 900, 200u * (0 + 1 + 3 + 4) + 100u * 2, 200, 200, 100 }));
    }

    [Test]
    public void AnEventNobodyReadsIsStillAStatement() => Assert.That(() => SpineBackend.CompileFrames([("unread.xs", """
        event Unread { uint n; }
        void Frame() { Send(); }
        [Threads(4)] void Send(uint i)
        {
            if (i == 0u) cmd.Emit(Unread(i)); else cmd.Emit(Unread(i + 1u));
            for (uint k = 0u; k < i; k++)
                cmd.Emit(Unread(k));
        }
        """)]), Throws.Nothing);

    private const string Ordered = """
        event Mark { uint place; }
        singleton Probe { uint marks; uint wrong; }
        void Frame() { Send(); Number(); }
        void Two(uint at) { cmd.Emit(Mark(at)); cmd.Emit(Mark(at + 1u)); }
        [Threads(50)] void Send(uint i) { cmd.Emit(Mark(i * 6u)); Two(i * 6u + 1u); cmd.Emit(Mark(i * 6u + 3u)); Two(i * 6u + 4u); }
        // A thread a row, in the stream's order.
        void Number(Mark m, Probe p) { p.marks++; if (m.place != _tid.x) p.wrong++; }
        """;

    [Test]
    public void AHelpersEventsKeepTheirPlaceAmongItsCallers()
    {
        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("ordered.xs", Ordered)]), frames: 1);
        Assert.That(probe[..2], Is.EqualTo(new uint[] { 300, 0 }));
    }
}
