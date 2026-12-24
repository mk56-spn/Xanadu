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
            system take_hits each event h of Hit { seen[0] = uint(h.damage); }
            system fire each i < 8 { emit Hit(damage: float(i)); }
            system fire_also each i < 4 { emit Hit(); }
            """;

        SpinePlan plan = SpineBackend.Compile([("hit.xs", src)]);
        string[] order = [.. plan.Doll1Steps.Select(step => step.Name)];
        string sort = SpineEvents.SortStep("Hit");
        int fire = order.ToList().IndexOf("fire");
        int fireAlso = order.ToList().IndexOf("fire_also");
        int sorted = order.ToList().IndexOf(sort);
        int take = order.ToList().IndexOf("take_hits");

        Assert.That(fire, Is.GreaterThanOrEqualTo(0));
        Assert.That(fireAlso, Is.GreaterThan(fire));
        Assert.That(sorted, Is.GreaterThan(fireAlso));
        Assert.That(take, Is.GreaterThan(sorted));
        Assert.That(plan.Doll1Steps.Single(step => step.Name == "take_hits").Args, Is.Not.Null);
        Assert.That(plan.Doll1Steps.Single(step => step.Name == sort).Shader.Spirv.Length, Is.GreaterThan(20));

        SpineEventSlot evt = plan.Events.Single();
        Assert.That((evt.Name, evt.Capacity, evt.SortSize, evt.Consumed), Is.EqualTo(("Hit", 4096, 4096, true)));
        Assert.That(plan.Doll1Steps.Single(step => step.Name == "fire").WritesSlots, Does.Contain(evt.BdaSlot));
        Assert.That(plan.Doll1Steps.Single(step => step.Name == "take_hits").ReadsSlots, Does.Contain(evt.BdaSlot));
        Assert.That(plan.Uses["fire"].Writes, Does.Contain("Hit"));
        Assert.That(plan.Uses["take_hits"].Reads, Does.Contain("Hit"));
    }

    [Test]
    public void EmitInAFragmentIsAnError()
    {
        const string src = """
            event Hit { float damage; }
            component Tint { float4 colour; }
            system look each fragment px of entity e (in Tint t)
            {
                emit Hit(damage: 1.0);
                merge t.colour into e.target with blend mix;
            }
            """;

        var error = Assert.Throws<XsError>(() => SpineBackend.Compile([("frag.xs", src)]));
        Assert.That(error!.Message, Does.Contain("emit").And.Contain("Doll 1"));
    }

    [Test]
    public void ADeclaredCapacityFlowsIntoThePlan()
    {
        const string src = """
            event Hit[16384] { float damage; }
            system fire each i < 4 { emit Hit(damage: 1.0); }
            system take each event h of Hit { float d = h.damage; }
            """;

        SpinePlan plan = SpineBackend.Compile([("hit.xs", src)]);
        SpineEventSlot evt = plan.Events.Single();
        Assert.That((evt.Capacity, evt.SortSize), Is.EqualTo((16384, 16384)));
    }

    [Test]
    public void AnEventNobodyConsumesStillCompiles()
    {
        const string src = """
            event Ping { uint at; }
            system fire each i < 4 { emit Ping(at: i); }
            """;

        SpinePlan plan = SpineBackend.Compile([("ping.xs", src)]);
        Assert.That(plan.Events.Single().Name, Is.EqualTo("Ping"));
        Assert.That(plan.Doll1Steps.Select(step => step.Name), Does.Not.Contain(SpineEvents.SortStep("Ping")));
        Assert.That(plan.Doll1Steps.Single(step => step.Name == "fire").Shader.Spirv.Length, Is.GreaterThan(20));
        Assert.That(plan.Uses["fire"].Writes, Does.Contain("Ping"));
    }

    [Test]
    public void ACapacityAboveTheSortLimitIsRefused()
    {
        const string src = """
            event Big[1048576] { float damage; }
            system fire each i < 4 { emit Big(damage: 1.0); }
            system take each event h of Big { float d = h.damage; }
            """;

        var error = Assert.Throws<XsError>(() => SpineBackend.Compile([("big.xs", src)]));
        Assert.That(error!.Message, Does.Contain("Big").And.Contain("1048576").And.Contain("the most a stream holds"));
    }

    [Test]
    public void EmsAndConsumersCannotFormACycle()
    {
        const string same = """
            event Hit { float damage; }
            system again each event h of Hit { emit Hit(damage: h.damage); }
            """;
        var self = Assert.Throws<XsError>(() => SpineBackend.Compile([("self.xs", same)]));
        Assert.That(self!.Message, Does.Contain("cycle").And.Contain("again"));

        const string two = """
            event Hit { float damage; }
            event Bolt { float damage; }
            system a each event h of Hit { emit Bolt(damage: h.damage); }
            system b each event h of Bolt { emit Hit(damage: h.damage); }
            """;
        var cycle = Assert.Throws<XsError>(() => SpineBackend.Compile([("cycle.xs", two)]));
        Assert.That(cycle!.Message, Does.Contain("cycle").And.Contain("a").And.Contain("b"));
    }
}
