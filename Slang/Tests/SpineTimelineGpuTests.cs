using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>What a frame did, counted for the IDE's TIMELINE (<see cref="SpineTimeline"/>), in an IDE build only.</summary>
[TestFixture]
public sealed class SpineTimelineGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // Frame 2 makes 5 Sparks and 3 Embers (a Spark too), and sends Hit 4 times; frame 4 deletes the Embers.
    private const string Source = """
        component Life { uint left; }
        event Hit { uint by; }
        event Later { uint by; }
        singleton Probe { uint hits; uint laters; }
        prefab Spark { Life; }
        prefab Ember : Spark { Life(7); }

        void Start() { Wait(); }
        void Wait() { cmd.EmitAfter(0.5, Later(1)); cmd.EmitAfter(2, Later(1)); cmd.EmitAfter(2.001, Later(1)); }
        void Frame() { Make(); Clear(); Count(); CountLater(); }
        void Make()
        {
            if (frameIndex != 2) return;
            for (uint i = 0; i < 5; i++) cmd.Spawn(Spark);
            for (uint i = 0; i < 3; i++) cmd.Spawn(Ember);
            for (uint i = 0; i < 4; i++) cmd.Emit(Hit(i));
        }
        void Clear(Entity e, Ember) { if (frameIndex == 4) cmd.Delete(e); }
        void Count(Hit hit) { Probe.hits += 1; }
        void CountLater(Later later) { Probe.laters += 1; }
        """;

    private static void Run(FrameProbe world, uint number)
    {
        world.World.Bridge.SetScalar(SpineTimeline.Run, in number);
        world.Run();
    }

    private static uint[] Words(FrameProbe world) => world.World.Bridge.ReadOutbox(new OutboxId<uint>(SpineTimeline.Outbox)).ToArray();

    private static uint Of(SpinePlan plan, uint[] counts, string prefab) =>
        counts[SpineTimeline.Prefabs(plan.Prefabs).ToList().FindIndex(p => p.Name == prefab)];

    [Test]
    public void AFramesSpawnsDeletesAndEventsAreCountedByName()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("counts.xs", Source)], watch: true);
        FrameProbe.Play(plan, world =>
        {
            Words(world);
            for (uint f = 0; f < 6; f++)
                Run(world, f + 1);
            uint[] words = Words(world);
            Assert.That(SpineTimeline.Newest(words), Is.EqualTo(6u));
            List<SpineTimelineRow> rows = [.. Enumerable.Range(1, 6).Select(n => SpineTimeline.Row(words, (uint)n)!)];
            Assert.That(rows.Select(r => r.Frame), Is.EqualTo(new uint[] { 0, 1, 2, 3, 4, 5 }));
            Assert.That(rows[2].Time, Is.EqualTo(2f / 240f).Within(1e-6f));
            Assert.That(rows.Select(r => Of(plan, r.Spawned, "Spark")), Is.EqualTo(new uint[] { 0, 0, 5, 0, 0, 0 }));
            Assert.That(rows.Select(r => Of(plan, r.Spawned, "Ember")), Is.EqualTo(new uint[] { 0, 0, 3, 0, 0, 0 }), "an entity counts for its own prefab, not for its base");
            Assert.That(rows.Select(r => Of(plan, r.Deleted, "Ember")), Is.EqualTo(new uint[] { 0, 0, 0, 0, 3, 0 }));
            Assert.That(rows.Sum(r => r.Spawned[SpineTimeline.Other]), Is.Zero, "the entities that events wait on aren't the game's");
            int hit = SpineTimeline.Events(plan.Events).ToList().FindIndex(e => e.Name == "Hit");
            Assert.That(rows.Select(r => r.Events[hit]), Is.EqualTo(new uint[] { 0, 0, 4, 0, 0, 0 }));
        });
    }

    [Test]
    public void WaitingEventsHaveTheTimeTheyAreDue()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("counts.xs", Source)], watch: true);
        FrameProbe.Play(plan, world =>
        {
            Words(world);
            Run(world, 1);
            List<SpineTimelineWaiting> waiting = SpineTimeline.ReadWaiting(plan, Words(world));
            Assert.That(waiting.Select(w => w.Count), Is.EqualTo(new uint[] { 1, 2 }), "two due within 1/16 s are one group");
            Assert.That(waiting[0].Due, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(waiting[1].Due, Is.EqualTo(2f).Within(1e-4f));
            Assert.That(waiting.Select(w => SpineTimeline.Events(plan.Events)[w.Event].Name), Is.All.EqualTo("Later"));
            for (uint f = 1; f < 125; f++)
                Run(world, f + 1);
            Assert.That(SpineTimeline.ReadWaiting(plan, Words(world)).Select(w => w.Count), Is.EqualTo(new uint[] { 2 }), "a sent event waits no more");
        });
    }

    [Test]
    public void AFrameLeftOutHasNoRowAndOldRowsGiveWay()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("counts.xs", Source)], watch: true);
        FrameProbe.Play(plan, world =>
        {
            Words(world);
            for (uint f = 0; f < 20; f++)
                Run(world, f == 2 ? 0 : f + 1);
            uint[] words = Words(world);
            Assert.That(SpineTimeline.Row(words, 3), Is.Null);
            Assert.That(SpineTimeline.Row(words, 4), Is.Null);
            Assert.That(Enumerable.Range(5, 16).Select(n => SpineTimeline.Row(words, (uint)n)?.Frame), Is.EqualTo(Enumerable.Range(4, 16).Select(f => (uint?)f)));
        });
    }

    [Test]
    public void AGameBuildCountsNothing() =>
        Assert.That(SpineTimeline.In(SpineBackend.CompileFrames([("counts.xs", Source)])), Is.False);
}
