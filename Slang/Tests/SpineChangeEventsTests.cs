using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using XSlang;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Structural-change events on the Spine (Docs/xslang/spine.md §9.4g), on snippets written here.</summary>
[TestFixture]
public sealed class SpineChangeEventsTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private static List<string> Order(SpinePlan plan) => [.. plan.Doll1Steps.Select(step => step.Name)];

    private static void AssertBefore(SpinePlan plan, string earlier, string later)
    {
        List<string> order = Order(plan);
        int a = order.IndexOf(earlier), b = order.IndexOf(later);
        Assert.That(a, Is.GreaterThanOrEqualTo(0), $"{earlier} is missing");
        Assert.That(b, Is.GreaterThanOrEqualTo(0), $"{later} is missing");
        Assert.That(a, Is.LessThan(b), $"{earlier} runs before {later}");
    }

    [Test]
    public void NoConsumerMeansNoStreamAndNoSortStep()
    {
        const string src = """
            component Health { float value; }
            tag Glow;
            system spawner once { let e = spawn; add Health(value: 1.0) to e; add Glow to e; }
            system remover each entity e (in Health h) { remove Health from e; remove Glow from e; }
            system wiper each entity e (in Health h) { despawn e; }
            """;

        SpinePlan plan = SpineBackend.Compile([("changes.xs", src)]);
        Assert.That(plan.Events, Is.Empty);
        Assert.That(plan.Doll1Steps.Select(step => step.Name), Has.None.StartsWith("xanaduEventSort_"));
    }

    [Test]
    public void SpawnedAndDespawnedAreRaisedByPlaybackAndConsumedAfterTheSort()
    {
        const string src = """
            component Health { float value; }
            outbox uint seen[4];
            system spawner once { let e = spawn; }
            system wiper each entity e (in Health h) { despawn e; }
            system on_spawn each event s of Spawned { seen[0] = s.entity.id; }
            system on_despawn each event s of Despawned { seen[1] = s.entity.id; }
            """;

        SpinePlan plan = SpineBackend.Compile([("changes.xs", src)]);
        SpineEventSlot spawned = plan.Events.Single(evt => evt.Name == "Spawned");
        SpineEventSlot despawned = plan.Events.Single(evt => evt.Name == "Despawned");
        Assert.That((spawned.Capacity, spawned.SortSize, spawned.Consumed, spawned.Change),
            Is.EqualTo((SpineEvents.DefaultCapacity, 4096, true, (ChangeEventKind?)ChangeEventKind.Spawned)));
        Assert.That((despawned.Capacity, despawned.SortSize, despawned.Consumed, despawned.Change),
            Is.EqualTo((SpineEvents.DefaultCapacity, 4096, true, (ChangeEventKind?)ChangeEventKind.Despawned)));
        Assert.That(spawned.Stride, Is.GreaterThan(0));
        Assert.That(despawned.Stride, Is.GreaterThan(0));

        AssertBefore(plan, "spawner", SpineEvents.SortStep("Spawned"));
        AssertBefore(plan, SpineEvents.SortStep("Spawned"), "on_spawn");
        AssertBefore(plan, "wiper", SpineEvents.SortStep("Despawned"));
        AssertBefore(plan, SpineEvents.SortStep("Despawned"), "on_despawn");

        Doll1Step spawn = plan.Doll1Steps.Single(step => step.Name == "on_spawn");
        Doll1Step despawn = plan.Doll1Steps.Single(step => step.Name == "on_despawn");
        Assert.That(spawn.Args, Is.Not.Null);
        Assert.That(spawn.ReadsSlots, Does.Contain(spawned.BdaSlot));
        Assert.That(despawn.Args, Is.Not.Null);
        Assert.That(despawn.ReadsSlots, Does.Contain(despawned.BdaSlot));
        Assert.That(plan.Uses["on_spawn"].Reads, Does.Contain("Spawned"));
        Assert.That(plan.Uses["on_despawn"].Reads, Does.Contain("Despawned"));
    }

    [Test]
    public void ComponentAndTagStreamsOnlyExistWhenConsumed()
    {
        const string src = """
            component Health { float value; }
            tag Glow;
            outbox uint seen[8];
            system spawner once { let e = spawn; add Health(value: 1.0) to e; add Glow to e; }
            system remover each entity e (in Health h) { remove Health from e; }
            system off each entity e with Glow { remove Glow from e; }
            system on_added each event a of Added<Health> { seen[0] = a.entity.id + uint(a.entity.gen); }
            system on_removed each event r of Removed<Health> { seen[1] = r.entity.id + uint(r.old.value); }
            system on_tag_added each event t of TagAdded<Glow> { seen[2] = t.entity.id; }
            system on_tag_removed each event t of TagRemoved<Glow> { seen[3] = t.entity.id; }
            """;

        SpinePlan plan = SpineBackend.Compile([("changes.xs", src)]);
        Assert.That(plan.Events.Select(evt => evt.Name),
            Is.EqualTo(new[] { "Added<Health>", "Removed<Health>", "TagAdded<Glow>", "TagRemoved<Glow>" }));
        Assert.That(plan.Events.Any(evt => evt.Name == "Spawned"), Is.False);
        uint healthKind = (uint)plan.Components.Single(c => c.Name == "Health").Kind;
        uint glowKind = (uint)plan.Tags.Single(t => t.Name == "Glow").Kind;
        SpineEventSlot added = plan.Events.Single(evt => evt.Name == "Added<Health>");
        SpineEventSlot removed = plan.Events.Single(evt => evt.Name == "Removed<Health>");
        SpineEventSlot tagAdded = plan.Events.Single(evt => evt.Name == "TagAdded<Glow>");
        SpineEventSlot tagRemoved = plan.Events.Single(evt => evt.Name == "TagRemoved<Glow>");
        Assert.That((added.Change, added.SubjectKind, added.Subject), Is.EqualTo((ChangeEventKind.Added, healthKind, "Health")));
        Assert.That((removed.Change, removed.SubjectKind, removed.Subject), Is.EqualTo((ChangeEventKind.Removed, healthKind, "Health")));
        Assert.That((tagAdded.Change, tagAdded.SubjectKind, tagAdded.Subject), Is.EqualTo((ChangeEventKind.TagAdded, glowKind, "Glow")));
        Assert.That((tagRemoved.Change, tagRemoved.SubjectKind, tagRemoved.Subject), Is.EqualTo((ChangeEventKind.TagRemoved, glowKind, "Glow")));
        Assert.That(removed.Stride, Is.GreaterThan(added.Stride));
        Assert.That(tagAdded.Stride, Is.EqualTo(added.Stride));

        AssertBefore(plan, SpineCpuComponents.Step, added.SortStep);
        AssertBefore(plan, "spawner", added.SortStep);
        AssertBefore(plan, added.SortStep, "on_added");
        AssertBefore(plan, "spawner", tagAdded.SortStep);
        AssertBefore(plan, tagAdded.SortStep, "on_tag_added");
        AssertBefore(plan, "remover", removed.SortStep);
        AssertBefore(plan, removed.SortStep, "on_removed");
        AssertBefore(plan, "off", tagRemoved.SortStep);
        AssertBefore(plan, tagRemoved.SortStep, "on_tag_removed");
    }

    [Test]
    public void AConsumerWhoseCommandsRaiseTheSameStreamIsACycle()
    {
        const string src = """
            component Health { float value; }
            system on_added each event a of Added<Health> { add Health(value: 1.0) to a.entity; }
            """;
        var error = Assert.Throws<XsError>(() => SpineBackend.Compile([("cycle.xs", src)]));
        Assert.That(error!.Message, Does.Contain("cycle").And.Contain("on_added"));

        const string helper = """
            component Health { float value; }
            void grant(Entity e) { set<Health>(e, Health(1.0)); }
            system on_added each event a of Added<Health> { grant(a.entity); }
            """;
        var viaHelper = Assert.Throws<XsError>(() => SpineBackend.Compile([("helper.xs", helper)]));
        Assert.That(viaHelper!.Message, Does.Contain("cycle").And.Contain("on_added"));
    }

    [Test]
    public void CommandsThatRaiseOtherStreamsAndInPlaceWritesAreNotCycles()
    {
        const string other = """
            component Health { float value; }
            tag Glow;
            system on_added each event a of Added<Health> { if (false) { let e = spawn; add Glow to e; } }
            """;
        SpinePlan plan = SpineBackend.Compile([("other.xs", other)]);
        AssertBefore(plan, SpineEvents.SortStep("Added_Health"), "on_added");

        const string inPlace = """
            component Health { float value; }
            system on_added each event a of Added<Health> { at<Health>(a.entity)->value = 1.0; }
            """;
        SpinePlan quiet = SpineBackend.Compile([("inplace.xs", inPlace)]);
        AssertBefore(quiet, SpineEvents.SortStep("Added_Health"), "on_added");
    }

    [Test]
    public void OutColumnsAndSetCallsOrderTheirStreams()
    {
        const string src = """
            component Health { float value; }
            component Summary { float total; }
            outbox uint seen[4];
            system give each entity e (out Health h) { h.value = 1.0; }
            system setter once { set<Summary>(Entity(1u, 0u), Summary(2.0)); }
            system on_added each event a of Added<Health> { seen[0] = a.entity.id; }
            system on_summary each event s of Added<Summary> { seen[1] = s.entity.id; }
            """;

        SpinePlan plan = SpineBackend.Compile([("out.xs", src)]);
        AssertBefore(plan, "give", SpineEvents.SortStep("Added_Health"));
        AssertBefore(plan, SpineEvents.SortStep("Added_Health"), "on_added");
        AssertBefore(plan, "setter", SpineEvents.SortStep("Added_Summary"));
        AssertBefore(plan, SpineEvents.SortStep("Added_Summary"), "on_summary");
    }

    [Test]
    public void TheCpuMirrorStepIsAnEmitterOfShapeStreams()
    {
        const string src = """
            component Health { float value; }
            outbox uint seen[2];
            system on_added each event a of Added<Health> { seen[0] = a.entity.id; }
            """;

        SpinePlan plan = SpineBackend.Compile([("cpu.xs", src)]);
        AssertBefore(plan, SpineCpuComponents.Step, SpineEvents.SortStep("Added_Health"));
        AssertBefore(plan, SpineEvents.SortStep("Added_Health"), "on_added");

        const string spawn = """
            outbox uint seen[1];
            system on_spawn each event s of Spawned { seen[0] = s.entity.id; }
            """;
        SpinePlan spawned = SpineBackend.Compile([("cpu_spawn.xs", spawn)]);
        AssertBefore(spawned, SpineCpuComponents.Step, SpineEvents.SortStep("Spawned"));
        AssertBefore(spawned, SpineEvents.SortStep("Spawned"), "on_spawn");
    }

    [Test]
    public void DeclaredAndBuiltInStreamsShareThePlan()
    {
        const string src = """
            event Hit { float damage; }
            component Health { float value; }
            outbox uint seen[4];
            system fire each i < 2 { emit Hit(damage: 1.0); }
            system on_hit each event h of Hit { seen[0] = uint(h.damage); }
            system spawner once { let e = spawn; }
            system on_spawn each event s of Spawned { seen[1] = s.entity.id; }
            """;

        SpinePlan plan = SpineBackend.Compile([("both.xs", src)]);
        Assert.That(plan.Events.Select(evt => evt.Name), Is.EquivalentTo(new[] { "Hit", "Spawned" }));
        AssertBefore(plan, "fire", SpineEvents.SortStep("Hit"));
        AssertBefore(plan, SpineEvents.SortStep("Hit"), "on_hit");
        AssertBefore(plan, "spawner", SpineEvents.SortStep("Spawned"));
        AssertBefore(plan, SpineEvents.SortStep("Spawned"), "on_spawn");
    }

    [Test]
    public void AConsumerOfSpawnedWhoseOwnCommandsSpawnIsACycle()
    {
        const string src = """
            component Health { float value; }
            system on_spawn each event s of Spawned { let e = spawn; }
            """;
        var error = Assert.Throws<XsError>(() => SpineBackend.Compile([("spawn_cycle.xs", src)]));
        Assert.That(error!.Message, Does.Contain("cycle").And.Contain("on_spawn"));
    }

    [Test]
    public void AConsumerWithNoPotentialEmitterStillRunsAfterTheSort()
    {
        const string src = """
            outbox uint seen[1];
            system on_spawn each event s of Spawned { seen[0] = s.entity.id; }
            """;
        SpinePlan plan = SpineBackend.Compile([("quiet.xs", src)]);
        AssertBefore(plan, SpineEvents.SortStep("Spawned"), "on_spawn");
    }

    [Test]
    public void FusedPlansCompileWithChangeStreams()
    {
        const string src = """
            component Health { float value; }
            tag Glow;
            outbox uint seen[4];
            system spawner once { let e = spawn; add Health(value: 1.0) to e; add Glow to e; }
            system wiper each entity e (in Health h) { despawn e; }
            system on_spawn each event s of Spawned { seen[0] = s.entity.id; }
            system on_despawn each event s of Despawned { seen[1] = s.entity.id; }
            """;
        SpinePlan plan = SpineBackend.Compile([("fused.xs", src)], fuse: true);
        Assert.That(plan.Fused, Is.Not.Empty);
        AssertBefore(plan, "spawner", SpineEvents.SortStep("Spawned"));
        AssertBefore(plan, SpineEvents.SortStep("Spawned"), "on_spawn");
    }

    [Test]
    public void RelationChangesRaiseStreamsOrderedAfterTheirRecordingSteps()
    {
        const string src = """
            relation Buff by kind { uint kind; float left; }
            tag Holder;
            outbox uint seen[4];
            system giver each i < 2 { Entity e = { i, 0u }; add Buff(kind: i, left: 1.0) to e; }
            system taker each entity e with Holder { remove Buff[1u] from e; }
            system on_added each event b of RelationAdded<Buff> { seen[0] = b.entity.id + b.key + uint(b.value.left); }
            system on_removed each event b of RelationRemoved<Buff> { seen[1] = b.entity.id + b.key + uint(b.old.left); }
            """;

        SpinePlan plan = SpineBackend.Compile([("rel_events.xs", src)]);
        Assert.That(plan.Events.Select(evt => evt.Name), Is.EqualTo(new[] { "RelationAdded<Buff>", "RelationRemoved<Buff>" }));
        SpineEventSlot added = plan.Events.Single(evt => evt.Name == "RelationAdded<Buff>");
        SpineEventSlot removed = plan.Events.Single(evt => evt.Name == "RelationRemoved<Buff>");
        Assert.That((added.Change, added.SubjectKind, added.Subject), Is.EqualTo((ChangeEventKind.RelationAdded, 0u, "Buff")));
        Assert.That((removed.Change, removed.SubjectKind, removed.Subject), Is.EqualTo((ChangeEventKind.RelationRemoved, 0u, "Buff")));
        Assert.That(added.Stride, Is.GreaterThan(0));
        Assert.That(removed.Stride, Is.GreaterThan(0));
        AssertBefore(plan, "giver", added.SortStep);
        AssertBefore(plan, added.SortStep, "on_added");
        AssertBefore(plan, "taker", removed.SortStep);
        AssertBefore(plan, removed.SortStep, "on_removed");
        Assert.That(plan.Doll1Steps.Single(step => step.Name == "on_added").ReadsSlots, Does.Contain(added.BdaSlot));
        Assert.That(plan.Uses["on_added"].Reads, Does.Contain("RelationAdded<Buff>"));
    }

    [Test]
    public void ADespawnIsAnEmitterOfRemovedLinkComponents()
    {
        const string src = """
            link component Owner { Entity target; }
            outbox uint seen[1];
            system wiper each entity e with Owner { despawn e; }
            system on_removed each event r of Removed<Owner> { seen[0] = r.entity.id; }
            """;

        SpinePlan plan = SpineBackend.Compile([("strip.xs", src)]);
        AssertBefore(plan, "wiper", SpineEvents.SortStep("Removed_Owner"));
        AssertBefore(plan, SpineEvents.SortStep("Removed_Owner"), "on_removed");
    }

    [Test]
    public void AConsumerOfRelationAddedWhoseOwnCommandsAddItIsACycle()
    {
        const string src = """
            relation Buff by kind { uint kind; float left; }
            system on_added each event b of RelationAdded<Buff> { add Buff(kind: 1u, left: 1.0) to b.entity; }
            """;

        var error = Assert.Throws<XsError>(() => SpineBackend.Compile([("rel_cycle.xs", src)]));
        Assert.That(error!.Message, Does.Contain("cycle").And.Contain("on_added"));
    }
}

