using System.Linq;
using NUnit.Framework;
using XSlang;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Relations on the Spine (Docs/xslang/spine.md §9.4f), on snippets written here.</summary>
[TestFixture]
public sealed class SpineRelationsTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Buffs = """
        relation Buff by kind { uint kind; float left; float4 colour; }
        relation Aim[64] by target { Entity target; float speed; }
        tag Holder;
        """;

    [Test]
    public void RelationsGetTheirSlotsStridesAndCapacities()
    {
        const string src = Buffs + """
            system give each i < 4
            {
                Entity e = spawn;
                add Holder to e;
                add Buff(kind: i, left: 2.0) to e;
                add Aim(target: e, speed: 1.0) to e;
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("buffs.xs", src)]);
        Assert.That(plan.Relations.Select(r => r.Name), Is.EqualTo(new[] { "Buff", "Aim" }));
        SpineRelationSlot buff = plan.Relations[0], aim = plan.Relations[1];
        Assert.That((buff.Ordinal, buff.Key, buff.Link, buff.Capacity, buff.SortSize), Is.EqualTo((0, "kind", false, SpineRelations.DefaultCapacity, 8192)));
        Assert.That((aim.Ordinal, aim.Key, aim.Link, aim.Capacity, aim.SortSize), Is.EqualTo((1, "target", true, 64, 128)));
        Assert.That(buff.Stride, Is.GreaterThanOrEqualTo(28));
        Assert.That(aim.Stride, Is.GreaterThanOrEqualTo(16));
        Assert.That(new[] { buff.RowsBdaSlot, buff.SpareBdaSlot, buff.WorkBdaSlot, aim.RowsBdaSlot }.Distinct().Count(), Is.EqualTo(4));
        // Adding is recorded, so playback runs after the step; the world's kinds don't grow by a relation.
        Assert.That(plan.Doll1Steps.Single(s => s.Name == "give").Records, Is.True);
        Assert.That(plan.Components.Select(c => c.Name).Concat(plan.Tags.Select(t => t.Name)), Does.Not.Contain("Buff").And.Not.Contain("Aim"));
        Assert.That(plan.Uses["give"].Writes, Does.Contain("Buff").And.Contain("Aim"));
    }

    [Test]
    public void ReadersAndTheRelationDomainCompile()
    {
        const string src = Buffs + """
            outbox uint seen[4];
            system read each entity e with Holder
            {
                let all = relations<Buff>(e);
                float sum = 0.0;
                for (uint i = 0u; i < all.count; i++) sum += all[i].left;
                if (has<Buff>(e, 2u) && has<Buff>(e)) at<Buff>(e, 2u)->left -= dt;
                seen[0] = count<Buff>(e) + uint(get<Buff>(e, 1u).left + sum);
                remove Buff[3u] from e;
                if (has<Aim>(e, e)) remove Aim[e] from e;
            }
            system tick each relation b of Buff of entity e
            {
                b.left -= dt;
                if (b.left <= 0.0) remove Buff[b.kind] from e;
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("buffs.xs", src)]);
        Doll1Step tick = plan.Doll1Steps.Single(s => s.Name == "tick");
        Assert.That(tick.Records, Is.True);
        Assert.That(tick.Batched, Is.True, "a relation domain's dispatch changes only with playback");
        Assert.That(tick.ReadsSlots, Does.Contain(plan.Relations[0].RowsBdaSlot));
        Assert.That(plan.Doll1Steps.Single(s => s.Name == "read").ReadsSlots, Does.Contain(plan.Relations[0].RowsBdaSlot));
        Assert.That(plan.Uses["tick"].Reads, Does.Contain("Buff"));
        Assert.That(plan.Playback.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void AHelperReadsRelations()
    {
        const string src = Buffs + """
            float strongest(Entity e) { let all = relations<Buff>(e); float most = 0.0; for (uint i = 0u; i < all.count; i++) most = max(most, all[i].left); return most; }
            outbox float best[1];
            system read each entity e with Holder { best[0] = strongest(e); }
            """;

        Assert.That(SpineBackend.Compile([("helper.xs", src)]).Relations, Has.Count.EqualTo(2));
    }

    [Test]
    public void AddingOrRemovingOutsideDoll1IsAnError()
    {
        const string src = """
            relation Buff by kind { uint kind; float left; }
            component Tint { float4 colour; }
            system look each fragment px of entity e (in Tint t)
            {
                add Buff(kind: 1u) to e;
                merge t.colour into e.target with blend mix;
            }
            """;

        var error = Assert.Throws<XsError>(() => SpineBackend.Compile([("frag.xs", src)]));
        Assert.That(error!.Message, Does.Contain("Buff").And.Contain("Doll 1"));
    }

    [Test]
    public void RemovingWithoutAKeyIsAnError()
    {
        const string src = """
            relation Buff by kind { uint kind; float left; }
            system drop each i < 4 { Entity e = { i, 1u }; remove Buff from e; }
            """;

        var error = Assert.Throws<XsError>(() => SpineBackend.Compile([("drop.xs", src)]));
        Assert.That(error!.Message, Does.Contain("remove Buff[key]"));
    }

    [TestCase("relation Big[9000] by kind { uint kind; }", "above 8192")]
    [TestCase("relation None[0] by kind { uint kind; }", "at least 1")]
    [TestCase("relation Soft by weight { float weight; }", "32-bit whole number")]
    public void CapacitiesAndKeysAreChecked(string declaration, string message)
    {
        var error = Assert.Throws<XsError>(() => SpineBackend.Compile([("caps.xs", declaration + "\nsystem idle once { }")]));
        Assert.That(error!.Message, Does.Contain(message));
    }

    [Test]
    public void APlanWithoutRelationsKeepsAnEmptyPlayback()
    {
        SpinePlan plan = SpineBackend.Compile([("none.xs", "component Spot { float x; }\nsystem idle once { }")]);
        Assert.That(plan.Relations, Is.Empty);
        Assert.That(plan.Playback.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void ALinkRelationListsItsIncomingLinksThroughTheIndex()
    {
        const string src = Buffs + """
            outbox uint seen[1];
            system aim each i < 4
            {
                Entity e = spawn;
                add Aim(target: e, speed: 1.0) to e;
            }
            system look each entity e with Holder
            {
                seen[0] = incomingCount<Aim>(e) + incomingEntity<Aim>(e, 0u).id;
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("aims.xs", src)]);
        SpineIndexSlot aim = plan.Indexes.Single(i => i.Name == "Aim");
        Assert.That(aim.Kind, Is.EqualTo(ComponentIndexKind.Link));
        int build = plan.Doll1Steps.ToList().FindIndex(s => s.Name == SpineIndex.BuildStep("Aim"));
        int look = plan.Doll1Steps.ToList().FindIndex(s => s.Name == "look");
        Assert.That(build, Is.GreaterThanOrEqualTo(0).And.LessThan(look));
        Assert.That(plan.Doll1Steps[build].Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void ARelationNothingLooksUpBuildsNoIndex() =>
        Assert.That(SpineBackend.Compile([("quiet.xs", Buffs + "\nsystem idle once { }")]).Indexes, Is.Empty);
}
