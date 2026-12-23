using System;
using System.Collections.Generic;
using System.Linq;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A value watched through a frame's steps (<see cref="SpineWatch"/>), for the IDE's FIND and HISTORY: the record names the
/// frame, the step that wrote it, what the value was and became, and the one event that step handled.
/// </summary>
[TestFixture]
public sealed class SpineWatchGpuTests
{
    // Play.combo counts up each frame, and Break puts it back to 0 on every fifth, handling one Missed. The Note entity is
    // made on frame 2, frozen (another archetype) on 4, loses its Score on 6, gets it again on 7 and is deleted on 9.
    private const string Source = """
        singleton Play { uint n; int combo; uint quiet; Entity note; }
        event Missed { uint lane; }
        component Score { float points; }
        tag Frozen;
        void Start() { Play.quiet = 7u; }
        void Frame() { Count(); Miss(); Break(); Life(); Earn(); }
        void Count() { Play.n++; Play.combo++; }
        void Miss() { if (Play.n % 5u == 0u) cmd.Emit(Missed(Play.n)); }
        void Break(Missed m) { Play.combo = 0; }
        void Life()
        {
            uint frame = Play.n - 1u;
            if (frame == 2u) { Entity e = cmd.Spawn(Score(1.5)); Play.note = e; }
            if (frame == 4u) cmd.Add(Play.note, Frozen);
            if (frame == 6u) cmd.Remove(Play.note, Score);
            if (frame == 7u) cmd.Add(Play.note, Score(9.0));
            if (frame == 9u) cmd.Delete(Play.note);
        }
        void Earn(ref Score s) { if (Play.n == 6u) s.points += 0.25; }
        """;

    /// <summary>Runs <paramref name="frames"/> frames watched as <paramref name="ask"/> says; a frame of <paramref name="cut"/> stops at a step.</summary>
    private static SpineWatchReport Watch(int frames, Func<SpinePlan, SpineWatchRequest> ask, DebugStepCut? cut = null)
    {
        SpinePlan plan = Plan.Value;
        SpineWatchRequest request = ask(plan);
        uint[] streams = SpineWatch.StreamsOf(plan);
        return GpuSpine.Require().Run(plan, device =>
        {
            using Texture target = Texture.Create2D(device, "spine:watch-test-target", 16, 16, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            world.Bridge.ReadOutbox(Seen);
            for (int f = 0; f < frames; f++)
            {
                SpineWatch.Words(request, f, streams, world.Bridge.WriteInbox(Asked, SpineWatch.WordCount(streams)));
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, f, f - 1, new SpineClock((uint)f, f / 240f, 1f / 240f, 0f), f == frames - 1 ? cut : null);
                device.WaitForFence(device.SubmitAndAcquireFence(commands));
                world.Listen(f);
            }
            return SpineWatch.Read(world.Bridge.ReadOutbox(Seen), request.Number)!;
        });
    }

    private static readonly InboxId<uint> Asked = new(SpineWatch.Inbox);
    private static readonly OutboxId<uint> Seen = new(SpineWatch.Outbox);
    private static readonly Lazy<SpinePlan> Plan = new(() =>
    {
        SpineBackend.LibraryPath = ShippedLibrary.Path;
        return SpineBackend.CompileFrames([("watch.xs", Source)], watch: true);
    });

    private static SpineWatchTarget Field(SpinePlan plan, string field)
    {
        SpineBufferSlot play = plan.Buffers.Single(b => b.Singleton && b.Shown == "Play");
        return new(SpineWatchPlace.Buffer, play.BdaSlot, 0, 0, 0, play.Fields[field]);
    }

    private static SpineWatchRequest Combo(SpinePlan plan, SpineWatchTest test, int literal, SpineMoment? after = null, SpineMoment? before = null, bool first = false) =>
        new(1, Field(plan, "combo"), test, (uint)literal, after ?? SpineMoment.Start, before ?? SpineMoment.End, first);

    private static string StepOf(SpineWatchRow row) => Plan.Value.Doll1Steps[row.At.Steps - 1].Label.Split('/')[^1];

    [Test]
    public void AConditionIsFoundAtItsFrameAndStep()
    {
        SpineWatchReport report = Watch(12, plan => Combo(plan, SpineWatchTest.Equal, 0));
        Assert.That(report.Rows.Select(r => (r.At.Frame, StepOf(r), (int)r.Old[0], (int)r.New[0])),
            Is.EqualTo(new[] { (4, "Break", 5, 0), (9, "Break", 5, 0) }), "true at the start (0 before any frame), it had to go false first");
        Assert.That(report.Rows[0].Events, Is.EqualTo(1));
        Assert.That(report.Rows[0].Event![0], Is.EqualTo(5), "the event Break was handling");
        SpineMoment first = report.Rows[0].At, second = report.Rows[1].At;
        Assert.That(Watch(12, plan => Combo(plan, SpineWatchTest.Equal, 0, first: true)).Rows.Single().At, Is.EqualTo(first));
        Assert.That(Watch(12, plan => Combo(plan, SpineWatchTest.Equal, 0, after: first)).Rows.Single().At, Is.EqualTo(second), "the next after one");
        Assert.That(Watch(12, plan => Combo(plan, SpineWatchTest.Equal, 0, before: second)).Rows[^1].At, Is.EqualTo(first), "the one before another");
    }

    [Test]
    public void OneNeverTrueOrAlwaysTrueIsNotFound()
    {
        SpineWatchReport never = Watch(6, plan => Combo(plan, SpineWatchTest.Greater, 99));
        Assert.That((never.Total, never.TrueSamples), Is.EqualTo((0L, 0L)));
        SpineWatchReport always = Watch(6, plan => Combo(plan, SpineWatchTest.GreaterEqual, 0));
        Assert.That((always.Total, always.TrueAtStart), Is.EqualTo((0L, true)));
        Assert.That(always.TrueSamples, Is.GreaterThan(6));
    }

    [Test]
    public void AFrameCutAtAStepIsNotSampledPastIt()
    {
        int miss = Plan.Value.Doll1Steps.ToList().FindIndex(s => s.Label.EndsWith("/Miss", StringComparison.Ordinal));
        SpineWatchReport report = Watch(5, plan => Combo(plan, SpineWatchTest.Changed, 0), new DebugStepCut(miss));
        Assert.That((report.Last, (int)report.Value[0]), Is.EqualTo((new SpineMoment(4, miss + 1), 5)));
    }

    [Test]
    public void AnEntitysValueIsFollowedThroughItsLife()
    {
        // The entity the source spawns, as its singleton holds it.
        uint[] note = Watch(4, plan => new(1, Field(plan, "note.id"), SpineWatchTest.Changed, 0, SpineMoment.Start, SpineMoment.End, false)).Value;
        uint[] revision = Watch(4, plan => new(1, Field(plan, "note.gen"), SpineWatchTest.Changed, 0, SpineMoment.Start, SpineMoment.End, false)).Value;
        SpineWatchReport report = Watch(12, plan =>
        {
            SpineComponentSlot score = plan.Components.Single(c => c.Name == "Score");
            return new(2, new(SpineWatchPlace.Component, 0, score.Kind, note[0], revision[0], score.Fields["points"]), SpineWatchTest.Changed, 0, SpineMoment.Start, SpineMoment.End, false);
        });
        const SpineWatchState none = SpineWatchState.NoEntity, lacks = SpineWatchState.NoComponent, has = SpineWatchState.Present;
        Assert.That(report.Rows.Select(r => (r.At.Frame, StepOf(r), r.OldState, r.NewState, BitConverter.UInt32BitsToSingle(r.New[0]))), Is.EqualTo(new[]
        {
            (2, "Life", none, has, 1.5f), (5, "Earn", has, has, 1.75f), (6, "Life", has, lacks, 0f), (7, "Life", lacks, has, 9f), (9, "Life", has, none, 0f),
        }), "moving to another archetype on frame 4 changes nothing");
        Assert.That(report.Rows[0].Events, Is.Null, "Life handles no event");
    }

    [Test]
    public void AGameBuildHasNone() => Assert.That(SpineWatch.In(SpineBackend.CompileFrames([("watch.xs", Source)])), Is.False);
}
