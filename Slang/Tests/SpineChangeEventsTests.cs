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
            void Frame() { Spawner(); Remover(); Wiper(); }
            void Spawner() { cmd.Spawn(Health(1.0), Glow); }
            void Remover(Entity e, Health) { cmd.Remove(e, Health, Glow); }
            void Wiper(Entity e, Health) { cmd.Delete(e); }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("changes.xs", src)]);
        Assert.That(plan.Events, Is.Empty);
        Assert.That(plan.Doll1Steps.Select(step => step.Name), Has.None.StartsWith("xanaduEventSort_"));
    }

    [Test]
    public void SpawnedAndDespawnedAreRaisedByPlaybackAndConsumedAfterTheSort()
    {
        const string src = """
            component Health { float value; }
            outbox uint seen[4];
            void Frame() { Spawner(); Wiper(); OnSpawn(); OnDespawn(); }
            void Spawner() { cmd.Spawn(); }
            void Wiper(Entity e, Health) { cmd.Delete(e); }
            void OnSpawn(Spawned s) { seen[0] = s.entity.id; }
            void OnDespawn(Deleted s) { seen[1] = s.entity.id; }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("changes.xs", src)]);
        SpineEventSlot spawned = plan.Events.Single(evt => evt.Name == "Spawned");
        SpineEventSlot despawned = plan.Events.Single(evt => evt.Name == "Despawned");
        Assert.That((spawned.Capacity, spawned.SortSize, spawned.Consumed, spawned.Change),
            Is.EqualTo((SpineEvents.DefaultCapacity, 4096, true, (ChangeEventKind?)ChangeEventKind.Spawned)));
        Assert.That((despawned.Capacity, despawned.SortSize, despawned.Consumed, despawned.Change),
            Is.EqualTo((SpineEvents.DefaultCapacity, 4096, true, (ChangeEventKind?)ChangeEventKind.Despawned)));
        Assert.That(spawned.Stride, Is.GreaterThan(0));
        Assert.That(despawned.Stride, Is.GreaterThan(0));

        AssertBefore(plan, "Spawner__0", SpineEvents.SortStep("Spawned"));
        AssertBefore(plan, SpineEvents.SortStep("Spawned"), "OnSpawn__0");
        AssertBefore(plan, "Wiper__0", SpineEvents.SortStep("Despawned"));
        AssertBefore(plan, SpineEvents.SortStep("Despawned"), "OnDespawn__0");

        Doll1Step spawn = plan.Doll1Steps.Single(step => step.Name == "OnSpawn__0");
        Doll1Step despawn = plan.Doll1Steps.Single(step => step.Name == "OnDespawn__0");
        Assert.That(spawn.Args, Is.Not.Null);
        Assert.That(spawn.ReadsSlots, Does.Contain(spawned.BdaSlot));
        Assert.That(despawn.Args, Is.Not.Null);
        Assert.That(despawn.ReadsSlots, Does.Contain(despawned.BdaSlot));
        Assert.That(plan.Uses["OnSpawn__0"].Reads, Does.Contain("Spawned"));
        Assert.That(plan.Uses["OnDespawn__0"].Reads, Does.Contain("Despawned"));
    }

    [Test]
    public void ComponentAndTagStreamsOnlyExistWhenConsumed()
    {
        const string src = """
            component Health { float value; }
            tag Glow;
            outbox uint seen[8];
            void Frame() { Spawner(); Remover(); Off(); OnAdded(); OnRemoved(); OnTagAdded(); OnTagRemoved(); }
            void Spawner() { cmd.Spawn(Health(1.0), Glow); }
            void Remover(Entity e, Health) { cmd.Remove(e, Health); }
            void Off(Entity e, Glow) { cmd.Remove(e, Glow); }
            void OnAdded(Added<Health> a) { seen[0] = a.entity.id + uint(a.entity.gen); }
            void OnRemoved(Removed<Health> r) { seen[1] = r.entity.id + uint(r.old.value); }
            void OnTagAdded(TagAdded<Glow> t) { seen[2] = t.entity.id; }
            void OnTagRemoved(TagRemoved<Glow> t) { seen[3] = t.entity.id; }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("changes.xs", src)]);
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
        AssertBefore(plan, "Spawner__0", added.SortStep);
        AssertBefore(plan, added.SortStep, "OnAdded__0");
        AssertBefore(plan, "Spawner__0", tagAdded.SortStep);
        AssertBefore(plan, tagAdded.SortStep, "OnTagAdded__0");
        AssertBefore(plan, "Remover__0", removed.SortStep);
        AssertBefore(plan, removed.SortStep, "OnRemoved__0");
        AssertBefore(plan, "Off__0", tagRemoved.SortStep);
        AssertBefore(plan, tagRemoved.SortStep, "OnTagRemoved__0");
    }

    [Test]
    public void AConsumerWhoseCommandsRaiseTheSameStreamIsACycle()
    {
        const string src = """
            component Health { float value; }
            void Frame() { OnAdded(); }
            void OnAdded(Added<Health> a) { cmd.Add(a.entity, Health(1.0)); }
            """;
        var error = Assert.Throws<XsError>(() => SpineBackend.CompileFrames([("cycle.xs", src)]));
        Assert.That(error!.Message, Does.Contain("OnAdded"));

        const string helper = """
            component Health { float value; }
            void grant(Entity e) { cmd.Add(e, Health(1.0)); }
            void Frame() { OnAdded(); }
            void OnAdded(Added<Health> a) { grant(a.entity); }
            """;
        var viaHelper = Assert.Throws<XsError>(() => SpineBackend.CompileFrames([("helper.xs", helper)]));
        Assert.That(viaHelper!.Message, Does.Contain("OnAdded"));
    }

    [Test]
    public void CommandsThatRaiseOtherStreamsAndInPlaceWritesAreNotCycles()
    {
        const string other = """
            component Health { float value; }
            tag Glow;
            void Frame() { OnAdded(); }
            void OnAdded(Added<Health> a) { if (a.entity.id == 0) cmd.Spawn(Glow); }
            """;
        SpinePlan plan = SpineBackend.CompileFrames([("other.xs", other)]);
        AssertBefore(plan, SpineEvents.SortStep("Added_Health"), "OnAdded__0");

        const string inPlace = """
            component Health { float value; }
            void Frame() { OnAdded(); }
            void OnAdded(Added<Health> a) { at<Health>(a.entity)->value = 1.0; }
            """;
        SpinePlan quiet = SpineBackend.CompileFrames([("inplace.xs", inPlace)]);
        AssertBefore(quiet, SpineEvents.SortStep("Added_Health"), "OnAdded__0");
    }

    [Test]
    public void OutColumnsAndAddsOrderTheirStreams()
    {
        const string src = """
            component Health { float value; }
            component Summary { float total; }
            outbox uint seen[4];
            void Frame() { Give(); Setter(); OnAdded(); OnSummary(); }
            void Give(out Health h) { h.value = 1.0; }
            void Setter() { cmd.Add(Entity(1, 0), Summary(2.0)); }
            void OnAdded(Added<Health> a) { seen[0] = a.entity.id; }
            void OnSummary(Added<Summary> s) { seen[1] = s.entity.id; }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("out.xs", src)]);
        AssertBefore(plan, "Give__0", SpineEvents.SortStep("Added_Health"));
        AssertBefore(plan, SpineEvents.SortStep("Added_Health"), "OnAdded__0");
        AssertBefore(plan, "Setter__0", SpineEvents.SortStep("Added_Summary"));
        AssertBefore(plan, SpineEvents.SortStep("Added_Summary"), "OnSummary__0");
    }

    [Test]
    public void TheCpuMirrorStepIsAnEmitterOfShapeStreams()
    {
        const string src = """
            component Health { float value; }
            outbox uint seen[2];
            void Frame() { OnAdded(); }
            void OnAdded(Added<Health> a) { seen[0] = a.entity.id; }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("cpu.xs", src)]);
        AssertBefore(plan, SpineCpuComponents.Step, SpineEvents.SortStep("Added_Health"));
        AssertBefore(plan, SpineEvents.SortStep("Added_Health"), "OnAdded__0");

        const string spawn = """
            outbox uint seen[1];
            void Frame() { OnSpawn(); }
            void OnSpawn(Spawned s) { seen[0] = s.entity.id; }
            """;
        SpinePlan spawned = SpineBackend.CompileFrames([("cpu_spawn.xs", spawn)]);
        AssertBefore(spawned, SpineCpuComponents.Step, SpineEvents.SortStep("Spawned"));
        AssertBefore(spawned, SpineEvents.SortStep("Spawned"), "OnSpawn__0");
    }

    [Test]
    public void DeclaredAndBuiltInStreamsShareThePlan()
    {
        const string src = """
            event Hit { float damage; }
            component Health { float value; }
            outbox uint seen[4];
            void Frame() { Fire(); OnHit(); Spawner(); OnSpawn(); }
            [Threads(2)] void Fire(uint i) { cmd.Emit(Hit(1.0)); }
            void OnHit(Hit h) { seen[0] = uint(h.damage); }
            void Spawner() { cmd.Spawn(); }
            void OnSpawn(Spawned s) { seen[1] = s.entity.id; }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("both.xs", src)]);
        Assert.That(plan.Events.Select(evt => evt.Name), Is.EquivalentTo(new[] { "Hit", "Spawned" }));
        AssertBefore(plan, "Fire__0", SpineEvents.SortStep("Hit"));
        AssertBefore(plan, SpineEvents.SortStep("Hit"), "OnHit__0");
        AssertBefore(plan, "Spawner__0", SpineEvents.SortStep("Spawned"));
        AssertBefore(plan, SpineEvents.SortStep("Spawned"), "OnSpawn__0");
    }

    [Test]
    public void AConsumerOfSpawnedWhoseOwnCommandsSpawnIsACycle()
    {
        const string src = """
            component Health { float value; }
            void Frame() { OnSpawn(); }
            void OnSpawn(Spawned s) { cmd.Spawn(Health(1.0)); }
            """;
        var error = Assert.Throws<XsError>(() => SpineBackend.CompileFrames([("spawn_cycle.xs", src)]));
        Assert.That(error!.Message, Does.Contain("OnSpawn"));
    }

    [Test]
    public void AConsumerWithNoPotentialEmitterStillRunsAfterTheSort()
    {
        const string src = """
            outbox uint seen[1];
            void Frame() { OnSpawn(); }
            void OnSpawn(Spawned s) { seen[0] = s.entity.id; }
            """;
        SpinePlan plan = SpineBackend.CompileFrames([("quiet.xs", src)]);
        AssertBefore(plan, SpineEvents.SortStep("Spawned"), "OnSpawn__0");
    }

    [Test]
    public void FusedPlansCompileWithChangeStreams()
    {
        const string src = """
            component Health { float value; }
            tag Glow;
            outbox uint seen[4];
            void Frame() { Spawner(); Wiper(); OnSpawn(); OnDespawn(); }
            void Spawner() { cmd.Spawn(Health(1.0), Glow); }
            void Wiper(Entity e, Health) { cmd.Delete(e); }
            void OnSpawn(Spawned s) { seen[0] = s.entity.id; }
            void OnDespawn(Deleted s) { seen[1] = s.entity.id; }
            """;
        SpinePlan plan = SpineBackend.CompileFrames([("fused.xs", src)], fuse: true);
        Assert.That(plan.Fused, Is.Not.Empty);
        AssertBefore(plan, "Spawner__0", SpineEvents.SortStep("Spawned"));
        AssertBefore(plan, SpineEvents.SortStep("Spawned"), "OnSpawn__0");
    }

    [Test]
    public void RelationChangesRaiseStreamsOrderedAfterTheirRecordingSteps()
    {
        const string src = """
            relation Buff by kind { uint kind; float left; }
            tag Holder;
            outbox uint seen[4];
            void Frame() { Giver(); Taker(); OnAdded(); OnRemoved(); }
            [Threads(2)] void Giver(uint i) { Entity e = { i, 0 }; cmd.Add(e, Buff(i, 1.0)); }
            void Taker(Entity e, Holder) { cmd.Remove(e, Buff(1)); }
            void OnAdded(RelationAdded<Buff> b) { seen[0] = b.entity.id + b.key + uint(b.value.left); }
            void OnRemoved(RelationRemoved<Buff> b) { seen[1] = b.entity.id + b.key + uint(b.old.left); }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("rel_events.xs", src)]);
        Assert.That(plan.Events.Select(evt => evt.Name), Is.EqualTo(new[] { "RelationAdded<Buff>", "RelationRemoved<Buff>" }));
        SpineEventSlot added = plan.Events.Single(evt => evt.Name == "RelationAdded<Buff>");
        SpineEventSlot removed = plan.Events.Single(evt => evt.Name == "RelationRemoved<Buff>");
        Assert.That((added.Change, added.SubjectKind, added.Subject), Is.EqualTo((ChangeEventKind.RelationAdded, 0u, "Buff")));
        Assert.That((removed.Change, removed.SubjectKind, removed.Subject), Is.EqualTo((ChangeEventKind.RelationRemoved, 0u, "Buff")));
        Assert.That(added.Stride, Is.GreaterThan(0));
        Assert.That(removed.Stride, Is.GreaterThan(0));
        AssertBefore(plan, "Giver__0", added.SortStep);
        AssertBefore(plan, added.SortStep, "OnAdded__0");
        AssertBefore(plan, "Taker__0", removed.SortStep);
        AssertBefore(plan, removed.SortStep, "OnRemoved__0");
        Assert.That(plan.Doll1Steps.Single(step => step.Name == "OnAdded__0").ReadsSlots, Does.Contain(added.BdaSlot));
        Assert.That(plan.Uses["OnAdded__0"].Reads, Does.Contain("RelationAdded<Buff>"));
    }

    [Test]
    public void ADespawnIsAnEmitterOfRemovedLinkComponents()
    {
        const string src = """
            link component Owner { Entity target; }
            outbox uint seen[1];
            void Frame() { Wiper(); OnRemoved(); }
            void Wiper(Entity e, Owner) { cmd.Delete(e); }
            void OnRemoved(Removed<Owner> r) { seen[0] = r.entity.id; }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("strip.xs", src)]);
        AssertBefore(plan, "Wiper__0", SpineEvents.SortStep("Removed_Owner"));
        AssertBefore(plan, SpineEvents.SortStep("Removed_Owner"), "OnRemoved__0");
    }

    [Test]
    public void AConsumerOfRelationAddedWhoseOwnCommandsAddItIsACycle()
    {
        const string src = """
            relation Buff by kind { uint kind; float left; }
            void Frame() { OnAdded(); }
            void OnAdded(RelationAdded<Buff> b) { cmd.Add(b.entity, Buff(1, 1.0)); }
            """;

        var error = Assert.Throws<XsError>(() => SpineBackend.CompileFrames([("rel_cycle.xs", src)]));
        Assert.That(error!.Message, Does.Contain("OnAdded"));
    }
}

