using System.Linq;
using NUnit.Framework;
using XSlang;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Typed events on the Spine (Docs/xslang/spine.md §9.4d), on snippets written here.</summary>
[TestFixture]
public sealed class SpineEventsTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void EmittersRunBeforeTheSortStepAndConsumersAfterIt()
    {
        const string src = """
            event Hit { Entity target; float damage; }
            outbox uint seen[1];
            void Frame() { Fire(); FireAlso(); TakeHits(); }
            [Threads(8)] void Fire(uint i) { cmd.Emit(Hit(ENTITY_NONE, float(i))); }
            [Threads(4)] void FireAlso(uint i) { cmd.Emit(Hit(ENTITY_NONE, 0.0)); }
            void TakeHits(Hit h) { seen[0] = uint(h.damage); }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("hit.xs", src)]);
        string[] order = [.. plan.Doll1Steps.Select(step => step.Name)];
        string sort = SpineEvents.SortStep("Hit");
        int fire = order.ToList().IndexOf("Fire__0");
        int fireAlso = order.ToList().IndexOf("FireAlso__0");
        int sorted = order.ToList().IndexOf(sort);
        int take = order.ToList().IndexOf("TakeHits__0");

        Assert.That(fire, Is.GreaterThanOrEqualTo(0));
        Assert.That(fireAlso, Is.GreaterThan(fire));
        Assert.That(sorted, Is.GreaterThan(fireAlso));
        Assert.That(take, Is.GreaterThan(sorted));
        Assert.That(plan.Doll1Steps.Single(step => step.Name == "TakeHits__0").Args, Is.Not.Null);
        Assert.That(plan.Doll1Steps.Single(step => step.Name == sort).Shader.Spirv.Length, Is.GreaterThan(20));

        SpineEventSlot evt = plan.Events.Single();
        Assert.That((evt.Name, evt.Capacity, evt.SortSize, evt.Consumed), Is.EqualTo(("Hit", 4096, 4096, true)));
        Assert.That(plan.Doll1Steps.Single(step => step.Name == "Fire__0").WritesSlots, Does.Contain(evt.BdaSlot));
        Assert.That(plan.Doll1Steps.Single(step => step.Name == "TakeHits__0").ReadsSlots, Does.Contain(evt.BdaSlot));
        Assert.That(plan.Uses["Fire__0"].Writes, Does.Contain("Hit"));
        Assert.That(plan.Uses["TakeHits__0"].Reads, Does.Contain("Hit"));
    }

    [Test]
    public void ADeclaredCapacityFlowsIntoThePlan()
    {
        const string src = """
            event Hit[16384] { float damage; }
            void Frame() { Fire(); Take(); }
            [Threads(4)] void Fire(uint i) { cmd.Emit(Hit(1.0)); }
            void Take(Hit h) { float d = h.damage; }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("hit.xs", src)]);
        SpineEventSlot evt = plan.Events.Single();
        Assert.That((evt.Capacity, evt.SortSize), Is.EqualTo((16384, 16384)));
    }

    [Test]
    public void AnEventNobodyConsumesStillCompiles()
    {
        const string src = """
            event Ping { uint at; }
            void Frame() { Fire(); }
            [Threads(4)] void Fire(uint i) { cmd.Emit(Ping(i)); }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("ping.xs", src)]);
        Assert.That(plan.Events.Single().Name, Is.EqualTo("Ping"));
        Assert.That(plan.Doll1Steps.Select(step => step.Name), Does.Not.Contain(SpineEvents.SortStep("Ping")));
        Assert.That(plan.Doll1Steps.Single(step => step.Name == "Fire__0").Shader.Spirv.Length, Is.GreaterThan(20));
        Assert.That(plan.Uses["Fire__0"].Writes, Does.Contain("Ping"));
    }

    [Test]
    public void ACapacityAboveTheSortLimitIsRefused()
    {
        const string src = """
            event Big[1048576] { float damage; }
            void Frame() { Fire(); Take(); }
            [Threads(4)] void Fire(uint i) { cmd.Emit(Big(1.0)); }
            void Take(Big h) { float d = h.damage; }
            """;

        var error = Assert.Throws<XsError>(() => SpineBackend.CompileFrames([("big.xs", src)]));
        Assert.That(error!.Message, Does.Contain("Big").And.Contain("1048576").And.Contain("the most a stream holds"));
    }
}
