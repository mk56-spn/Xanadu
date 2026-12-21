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

        void Frame()
        {
            Tick();
            if (Game.frame == 1u) { Make(); Strike(); Added1(); Listen(); Count(); CountHurt(); Buffs(); Parents(); End(); Left(); }
        }
        void Tick() { Game.frame++; }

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
        void Added1(Added<Hurt> a) { Probe.added++; }
        void Listen(Hit h) { Probe.hits++; Probe.unordered += h.place % 10u; }
        void Count(in Health h) { Probe.bodies++; Probe.hp += h.hp; }
        void CountHurt(Hurt) { Probe.hurt++; }
        void Buffs(in Buff b) { Probe.buffs += b.left; }
        void Parents(Entity e, Body, !Lane) { Probe.children += childCount(e); }
        void End(Entity e, Hurt) { Finish(e); }
        void Left(Body) { Probe.left++; }
        """;

    [Test]
    public void AHelpersCommandsAreItsCallers()
    {
        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("helpers.xs", Source)]), frames: 2);
        // place = index * 10 + 1: odd multiples of ten are 3 mod 4, even ones 1 mod 4, so half are hurt and half send one more.
        Assert.That(probe[..9], Is.EqualTo(new uint[] { 300, 3000, 100, 200, 900, 200u * (0 + 1 + 3 + 4) + 100u * 2, 200, 200, 100 }));
    }

    private const string Counted = """
        component Health { uint hp; }
        tag Hurt;
        prefab Body { Health(1u); }
        singleton Probe { uint bodies; uint hurt; uint made; }

        void Start() { for (uint i = 0u; i < 5u; i++) cmd.Spawn(Body); cmd.Spawn(Body, Hurt); }
        void Frame() { CountThem(); }
        uint hurtOnes() { return Count<Hurt>(); }
        void CountThem() { Probe.bodies = Count<Health>(); Probe.hurt = hurtOnes(); Probe.made = Count<Body>(); }
        """;

    [Test]
    public void ABodyCountsEntities() =>
        Assert.That(FrameProbe.Run(SpineBackend.CompileFrames([("counted.xs", Counted)]), frames: 2)[..3], Is.EqualTo(new uint[] { 6, 1, 6 }));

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
        void Number(Mark m) { Probe.marks++; if (m.place != _tid.x) Probe.wrong++; }
        """;

    [Test]
    public void AHelpersEventsKeepTheirPlaceAmongItsCallers()
    {
        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("ordered.xs", Ordered)]), frames: 1);
        Assert.That(probe[..2], Is.EqualTo(new uint[] { 300, 0 }));
    }

    // Three helpers of one name, one of them sending events, and another module's helper of that name too.
    private const string Tally = """
        module lib.tally;
        public event Sent { uint n; }
        public void add(inout uint sum, uint n) { sum += n; }
        public void add(inout uint sum, int n) { sum += 1000 + uint(abs(n)); }
        public void add(inout uint sum, uint n, uint times) { for (uint i = 0; i < times; i++) { add(sum, n); cmd.Emit(Sent(n)); } }
        """;
    private const string Shared = """
        module game;
        using lib.tally as tally;
        singleton Probe { uint sum; uint own; uint sent; }
        void Frame() { Fill(); Hear(); }
        uint add(uint n) { return n + 1; }
        void Fill()
        {
            uint three = 3;
            tally.add(Probe.sum, three);
            tally.add(Probe.sum, -2);
            tally.add(Probe.sum, three, 4);
            Probe.own = add(three);
        }
        void Hear(tally.Sent s) { Probe.sent += s.n; }
        """;

    [Test]
    public void HelpersOfOneNameArePickedByTheirParameters() => Assert.That(
        FrameProbe.Run(SpineBackend.CompileFrames([("tally.xs", Tally), ("game.xs", Shared)]), frames: 1)[..3],
        Is.EqualTo(new uint[] { 3 + 1002 + 12, 4, 12 }));

    // Helpers that write singletons from one thread and from many, read by code that calls them, by a condition and by a look.
    private const string Globals = """
        module game;
        using lib.words as words;
        component Health { uint hp = 1; }
        prefab Body { Health(2); }
        prefab Holder { Health(7); }
        prefab Title { words.say("Song", 3); }
        singleton Game { uint frame; uint lives = 5; }
        singleton Boss : Holder { }
        singleton Banner : Title { }
        singleton Probe { uint bodies; uint most; uint unique; uint boss; uint ended; uint open; uint title; uint banner; uint id; uint spawned; uint local; }

        void Frame()
        {
            Tick();
            if (Game.frame == 1) Make();
            if (ended() && over(0)) Count();
            if (!ended()) Wrong();
            Tell();
        }
        void Tick() { next(); }
        void next() { Game.frame++; Boss.hp = Boss.hp * 2; }
        bool ended() { return Game.frame >= 2; }
        bool over(uint n) { return Game.lives > n; }
        Health healthOf(uint hp) { Health h; h.hp = hp; return h; }
        [Threads(100)] void Make(uint i) { cmd.Spawn(Body, healthOf(i)); if (i == 0) { cmd.Spawn(Title); cmd.Spawn(Body, words.say("Title", 1)); } }
        void count(uint hp) { Probe.bodies++; Probe.most = max(Probe.most, hp); if (Probe.unique++ == 0) Boss.hp += 1; }
        void Count(in Health h, Body) { count(h.hp); }
        void Wrong() { Probe.open++; }
        void Tell()
        {
            uint Game = 9;
            Probe.local = Game; Probe.boss = Boss.hp; Probe.ended = ended() ? 1 : 0; Probe.banner = Banner.total;
            Probe.id = Boss.id == 0 ? 0 : has<Holder>(Boss) ? 1 : 2;
        }
        """;
    private const string Words = """
        module lib.words;
        public component Words { uint total; uint times; }
        public Words say(Characters s, uint times) { Words w; w.times = times; w.total = 0; for (uint i = 0; i < s.count; i++) w.total += s.points[i] * times; return w; }
        """;

    [Test]
    public void AHelperReadsAndWritesSingletons()
    {
        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("words.xs", Words), ("game.xs", Globals)]), frames: 2);
        uint song = 3u * ('S' + 'o' + 'n' + 'g');
        Assert.That(probe[..9], Is.EqualTo(new uint[] { 101, 99, 101, 29, 1, 1, 0, song, 1 }));
        Assert.That(probe[10], Is.EqualTo(9), "a variable hides a singleton of its name");
    }

    [Test]
    public void ManyThreadsAssignBitwiseAtomicsAndSingletonComponents()
    {
        const string src = """
            component Box { uint val; }
            singleton Holder { Box; }
            singleton State { uint tab; uint bits; uint cleared = 0xFu; uint toggled; }
            singleton Probe { uint tab; uint bits; uint cleared; uint toggled; uint box; }
            event Click { Entity target; uint tab; }

            void Frame() { Emit(); Handle(); Read(); }
            void bump(inout Box b, uint v) { b.val = v; }
            void Emit() { cmd.Emit(Click(Holder, 7u)); }
            void Handle(Entity e, Click[] clicks)
            {
                State.tab = clicks[0].tab;
                State.bits |= 1u << 2;
                State.bits |= 1u << 0;
                State.cleared &= 0x5u;
                State.toggled ^= 0x3u;
                Holder.Box.val = 42u;
            }
            void Read()
            {
                bump(Holder.Box, Holder.Box.val + 1u);
                Probe.tab = State.tab;
                Probe.bits = State.bits;
                Probe.cleared = State.cleared;
                Probe.toggled = State.toggled;
                Probe.box = Holder.Box.val;
            }
            """;

        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("many.xs", src)]), frames: 1);
        Assert.That(probe[..5], Is.EqualTo(new uint[] { 7u, 5u, 5u, 3u, 43u }));
    }
}
