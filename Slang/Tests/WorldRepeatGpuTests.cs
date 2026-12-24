using System;
using System.Linq;
using NUnit.Framework;
using Xanadu.Core.Storage;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A world whose game is in its <c>FixedStep</c> comes out the same however its frames fall, whichever threads run first and
/// whenever its tables grow (Docs/xslang/frame-lists.md §7.1): every part of it hashes alike at the same moment.
/// </summary>
[TestFixture]
public sealed class WorldRepeatGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    /// <summary>Some of many threads spawn, delete, add and remove, so rows move and ids are used again; events are read in order.</summary>
    private const string Churn = """
        component Life { uint left; uint seed; }
        component Heat { float value; }
        component Trail { Entity last; uint order; }
        tag Hot;
        relation Mark by key { uint key; uint n; }
        event Born { Entity entity; uint seed; }
        prefab Spark { Life; Heat(1.0); }
        singleton Tally { uint steps; uint born; uint chain; uint sum; }

        uint Mix(uint x) { x ^= x >> 16u; x *= 0x7feb352du; x ^= x >> 15u; x *= 0x846ca68bu; return x ^ (x >> 16u); }

        void Start() { Seed(); }
        [Threads(64)] void Seed(uint i) { cmd.Spawn(Spark, Life(20u + i % 7u, Mix(i + 1u))); }

        void FixedStep() { Turn(); Live(); Split(); Warm(); Marks(); Listen(); Sum(); }
        void Turn() { Tally.steps++; }
        void Live(Entity e, ref Life l)
        {
            l.seed = Mix(l.seed);
            if (l.left == 0u) cmd.Delete(e); else l.left--;
        }
        void Split(Entity e, in Life l)
        {
            if (l.seed % 12u != 0u) return;
            for (uint k = 0u; k <= l.seed % 3u; k++)
            {
                uint seed = Mix(l.seed + k + 77u);
                Entity made = cmd.Spawn(Spark, Life(5u + seed % 30u, seed), Trail(e, k));
                cmd.Emit(Born(made, seed));
            }
        }
        void Warm(Entity e, ref Heat h, in Life l)
        {
            h.value = h.value * 0.99 + float(l.seed % 100u) * 0.001;
            if (l.seed % 5u == 0u) cmd.Add(e, Hot); else if (l.seed % 7u == 0u) cmd.Remove(e, Hot);
        }
        void Marks(Entity e, Hot, in Life l) { cmd.Add(e, Mark(l.seed % 4u, Tally.steps)); }
        void Listen(Born b) { Tally.born++; Tally.chain += Mix(b.seed ^ b.entity.id); }
        void Sum(in Heat h) { Tally.sum += uint(h.value * 1000.0); }

        void Frame() { }
        """;

    /// <summary>A world that begins with room for little and is soon past it, in ids, rows, events and a table of its own.</summary>
    private const string Grows = """
        component Place { float4 at; float4 more; }
        component Number { uint n; }
        prefab Thing { Place; Number; }
        event Made { uint n; }
        singleton Tally { uint steps; uint things; uint heard; uint chain; }

        void FixedStep() { Turn(); Make(); Move(); Listen(); Cull(); }
        void Turn() { Tally.steps++; }
        [Threads(3000)] void Make(uint i) { cmd.Spawn(Thing, Number(i)); if (i % 16u == 0u) cmd.Emit(Made(i)); }
        void Move(ref Place p, in Number n) { p.at.x += float(n.n) * 0.25; p.more = p.at * 0.5; }
        void Listen(Made m) { Tally.heard++; Tally.chain += m.n * m.n; }
        void Cull(Entity e, in Number n) { if (n.n % 5u == Tally.steps % 5u) cmd.Delete(e); }

        void Frame() { }
        """;

    /// <summary>The same churn, with parts of things going off and on, and systems that see only what is new.</summary>
    private static readonly string Watched = Churn.Replace("component Heat", "[CanSwitch] component Heat").Replace("Sum(); }", "Sum(); Flip(); Seen(); Nap(); Awake(); }") + """

        component Count { uint seen; uint flips; }
        void Flip(Entity e, in Life l)
        {
            if (l.seed % 3u == 0u) switchOff<Heat>(e); else if (l.seed % 3u == 1u) switchOn<Heat>(e);
            if (l.seed % 11u == 0u) cmd.Add(e, Count(l.seed % 5u, 0u));
        }
        void Seen([Changed] in Heat h, [Changed] in Life l, ref Count c) { c.seen++; Tally.chain += Mix(l.seed + c.seen); }
        void Nap(Entity e, ref Count c) { c.flips++; if (c.seen % 4u == 3u) switchOff(e); }
        void Awake(Entity e, [Changed] in Count c) { if (c.flips % 2u == 0u) switchOff<Heat>(e); Tally.sum += c.flips; }
        """;

    private static readonly double[] Moments = [0.25, 0.5];

    private static void Alike(string source, string text, Func<SpinePlan, WorldRuns.Seen[]> runs)
    {
        SpinePlan plan = SpineBackend.CompileFrames([("repeat.xs", source)]);
        WorldRuns.Seen first = WorldRuns.Run(plan, WorldRuns.Even(240, 0.5), Moments);
        foreach (WorldRuns.Seen other in runs(plan))
            Assert.That(first.Differs(other), Is.Null, text);
    }

    [Test]
    public void EveryRunIsTheSame([Values(nameof(Churn), nameof(Grows), nameof(Watched))] string scene) =>
        Alike(Source(scene), "the same frames again", plan => [WorldRuns.Run(plan, WorldRuns.Even(240, 0.5), Moments), WorldRuns.Run(plan, WorldRuns.Even(240, 0.5), Moments, late: 3)]);

    [Test]
    public void EveryFrameTimeIsTheSame([Values(nameof(Churn), nameof(Grows), nameof(Watched))] string scene) =>
        Alike(Source(scene), "other frame times", plan => [WorldRuns.Run(plan, WorldRuns.Even(60, 0.5), Moments), WorldRuns.Run(plan, WorldRuns.Even(28, 0.5).Append(0.5).Append(0.25).Distinct().Order().ToArray(), Moments),
            WorldRuns.Run(plan, WorldRuns.Uneven(5, 0.5), Moments)]);

    [Test]
    public void EveryCopyIsTheSame([Values(nameof(Churn), nameof(Grows), nameof(Watched))] string scene) =>
        Alike(Source(scene), "copies side by side", plan => WorldRuns.Together(plan, 3, WorldRuns.Even(120, 0.5), Moments));

    private static string Source(string scene) => scene switch { nameof(Churn) => Churn, nameof(Grows) => Grows, _ => Watched };

    [Test]
    public void ASnapshotOfAWorldHeldForRoomIsTakenAgain() => FrameProbe.Play(SpineBackend.CompileFrames([("held.xs", "singleton Probe { uint n; }\n" + Grows)]), world =>
    {
        const int Taken = 24;
        for (int slot = 0; slot < Taken; slot++)
        {
            world.World.Snapshot(slot, spill: true);
            world.Frame(slot / 30.0, 1 / 30.0, late: 3);
        }
        for (int tries = 0; Enumerable.Range(0, Taken).Any(slot => world.World.SnapshotInfo(slot) is not { InRam: true }); tries++)
        {
            Assert.That(tries, Is.LessThan(500), "every snapshot reached RAM");
            world.Frame((Taken + tries) / 30.0, 1 / 30.0);
            System.Threading.Thread.Sleep(2);
        }
        foreach (int slot in Enumerable.Range(0, Taken))
        {
            Assert.That(world.World.ExportSnapshot(slot, out SpineBackup? backup));
            byte[] meta = backup!.Sections.First(section => section.Part == SpineBackupPart.Meta).Bytes;
            Assert.That(System.BitConverter.ToUInt32(meta, SpineWorldLayout.HeldWord * 4), Is.Zero, $"snapshot {slot} is of a whole frame");
        }
    });

    [TestCase(nameof(Churn)), TestCase(nameof(Grows)), TestCase(nameof(Watched))]
    public void AWorldPutBackPlaysOnAsItDid(string scene) => FrameProbe.Play(SpineBackend.CompileFrames([("back.xs", "singleton Probe { uint n; }\n" + Source(scene))]), world =>
    {
        const int Until = 30, From = 12;
        void Play(int from, int to)
        {
            for (int f = from; f < to; f++)
                world.Frame((f + 1) / 60.0, 1 / 60.0);
        }

        Play(0, From);
        world.Backup(0, From);
        Play(From + 1, Until);
        SpineBackup first = world.Backup(1, Until);
        Assert.That(world.World.Restore(0));
        Play(From, Until);
        Assert.That(SpineWorldHash.Differ(SpineWorldHash.Of(first), SpineWorldHash.Of(world.Backup(2, Until))), Is.Empty);
    });

    /// <summary>Paused with an event on its way: nothing of the world moves, and the event comes when its game time has passed.</summary>
    [Test]
    public void APausedWorldStandsStill() => FrameProbe.Play(SpineBackend.CompileFrames([("paused.xs", """
        singleton Probe { uint late; }
        event Late { uint n; }
        """ + "\n" + Churn.Replace("void FixedStep() { ", "void FixedStep() { Send(); Hear(); ").Replace("void Frame() { }", """
        void Send() { if (Tally.steps == 40u) cmd.EmitAfter(0.1, Late(1u)); }
        void Hear(Late l) { Probe.late = Tally.steps; }
        void Frame() { Stop(); }
        void Stop() { if (Tally.steps >= 48u && Tally.steps < 60u) GameClock.paused = true; }
        """))]), world =>
    {
        for (int f = 0; f < 20; f++)
            world.Frame((f + 1) / 60.0, 1 / 60.0);
        SpineBackup first = world.Backup(0, 20);
        for (int f = 21; f < 60; f++)
            world.Frame((f + 1) / 60.0, 1 / 60.0);
        Assert.That(SpineWorldHash.Differ(SpineWorldHash.Of(first), SpineWorldHash.Of(world.Backup(1, 60))), Is.Empty);
    });

    /// <summary>
    /// More events than their stream has room for, then a wait for a relation's room: the stream grows inside the frame it lost rows in,
    /// and what is read after is the rows it kept, each once.
    /// </summary>
    [Test]
    public void AStreamThatGrowsInAHeldFrameHoldsOnlyWhatItKept()
    {
        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("lost.xs", """
            singleton Probe { uint frame; uint first; uint wrong; uint later; }
            component Number { uint n; }
            relation Mark by key { uint key; }
            event Sent { uint n; }
            prefab Thing { Number; }
            void Start() { Make(); }
            [Threads(9000)] void Make(uint i) { cmd.Spawn(Thing, Number(i)); }
            void Frame() { if (Probe.frame == 3 || Probe.frame == 8) Send(); if (Probe.frame == 3) Marks(); Read(); Turn(); }
            [Threads(9000)] void Send(uint i) { cmd.Emit(Sent(i + 1)); }
            void Marks(Entity e, in Number n) { cmd.Add(e, Mark(n.n % 3)); }
            void Read(Sent s) { if (Probe.frame == 3) Probe.first++; else Probe.later++; if (s.n == 0 || s.n > 9000) Probe.wrong++; }
            void Turn() { Probe.frame++; }
            """)]), 12);
        Assert.That(probe[1..4], Is.EqualTo(new uint[] { SpineEvents.DefaultCapacity, 0, 9000 }));
    }
}
