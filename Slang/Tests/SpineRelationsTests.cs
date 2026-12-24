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
            void Frame() { Give(); }
            [Threads(4)] void Give(uint i) { Entity e = cmd.Spawn(Holder, Buff(kind: i, left: 2.0)); cmd.Add(e, Aim(e, 1.0)); }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("buffs.xs", src)]);
        Assert.That(plan.Relations.Select(r => r.Name), Is.EqualTo(new[] { "Buff", "Aim" }));
        SpineRelationSlot buff = plan.Relations[0], aim = plan.Relations[1];
        Assert.That((buff.Ordinal, buff.Key, buff.Link, buff.Capacity), Is.EqualTo((0, "kind", false, SpineRelations.DefaultCapacity)));
        Assert.That((aim.Ordinal, aim.Key, aim.Link, aim.Capacity), Is.EqualTo((1, "target", true, 64)));
        Assert.That(buff.Stride, Is.GreaterThanOrEqualTo(28));
        Assert.That(aim.Stride, Is.GreaterThanOrEqualTo(16));
        Assert.That(new[] { buff.RowsBdaSlot, buff.SpareBdaSlot, buff.WorkBdaSlot, aim.RowsBdaSlot }.Distinct().Count(), Is.EqualTo(4));
        // Adding is recorded, so playback runs after the step; the world's kinds don't grow by a relation.
        Assert.That(plan.Doll1Steps.Single(s => s.Name == "Give__0").Records, Is.True);
        Assert.That(plan.Components.Select(c => c.Name).Concat(plan.Tags.Select(t => t.Name)), Does.Not.Contain("Buff").And.Not.Contain("Aim"));
        Assert.That(plan.Uses["Give__0"].Writes, Does.Contain("Buff").And.Contain("Aim"));
    }

    [Test]
    public void ReadersAndTheRelationDomainCompile()
    {
        const string src = Buffs + """
            outbox uint seen[4];
            void Frame() { Read(); Tick(); }
            void Read(Entity e, Holder)
            {
                var all = relations<Buff>(e);
                float sum = 0.0;
                for (uint i = 0u; i < all.count; i++) sum += all[i].left;
                if (has<Buff>(e, 2u) && has<Buff>(e)) at<Buff>(e, 2u)->left -= dt;
                seen[0] = count<Buff>(e) + uint(get<Buff>(e, 1u).left + sum);
                cmd.Remove(e, Buff(3));
                if (has<Aim>(e, e)) cmd.Remove(e, Aim(e));
            }
            void Tick(ref Buff b, Entity e)
            {
                b.left -= dt;
                if (b.left <= 0.0) cmd.Remove(e, Buff(b.kind));
            }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("buffs.xs", src)]);
        Doll1Step tick = plan.Doll1Steps.Single(s => s.Name == "Tick__0");
        Assert.That(tick.Records, Is.True);
        Assert.That(tick.Batched, Is.True, "a relation domain's dispatch changes only with playback");
        Assert.That(tick.ReadsSlots, Does.Contain(plan.Relations[0].RowsBdaSlot));
        Assert.That(plan.Doll1Steps.Single(s => s.Name == "Read__0").ReadsSlots, Does.Contain(plan.Relations[0].RowsBdaSlot));
        Assert.That(plan.Uses["Tick__0"].Reads, Does.Contain("Buff"));
        Assert.That(plan.Playback.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void AHelperReadsRelations()
    {
        const string src = Buffs + """
            float strongest(Entity e) { var all = relations<Buff>(e); float most = 0.0; for (uint i = 0u; i < all.count; i++) most = max(most, all[i].left); return most; }
            outbox float best[1];
            void Frame() { Read(); }
            void Read(Entity e, Holder) { best[0] = strongest(e); }
            """;

        Assert.That(SpineBackend.CompileFrames([("helper.xs", src)]).Relations, Has.Count.EqualTo(2));
    }

    [Test]
    public void RemovingWithoutAKeyIsAnError()
    {
        const string src = """
            relation Buff by kind { uint kind; float left; }
            void Frame() { Drop(); }
            [Threads(4)] void Drop(uint i) { Entity e = { i, 1 }; cmd.Remove(e, Buff); }
            """;

        var error = Assert.Throws<XsError>(() => SpineBackend.CompileFrames([("drop.xs", src)]));
        Assert.That(error!.Message, Does.Contain("Buff").And.Contain("key"));
    }

    [TestCase("relation Big[5000000] by kind { uint kind; }", "above 4194304")]
    [TestCase("relation None[0] by kind { uint kind; }", "at least 1")]
    [TestCase("relation Soft by weight { float weight; }", "32-bit whole number")]
    public void CapacitiesAndKeysAreChecked(string declaration, string message)
    {
        var error = Assert.Throws<XsError>(() => SpineBackend.CompileFrames([("caps.xs", declaration + "\nvoid Frame() { }")]));
        Assert.That(error!.Message, Does.Contain(message));
    }

    [Test]
    public void APlanWithoutRelationsKeepsAnEmptyPlayback()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("none.xs", "component Spot { float x; }\nvoid Frame() { }")]);
        Assert.That(plan.Relations, Is.Empty);
        Assert.That(plan.Playback.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void ALinkRelationListsItsIncomingLinksThroughTheIndex()
    {
        const string src = Buffs + """
            outbox uint seen[1];
            void Frame() { TakeAim(); Look(); }
            [Threads(4)] void TakeAim(uint i) { Entity e = cmd.Spawn(Holder); cmd.Add(e, Aim(e, 1.0)); }
            void Look(Entity e, Holder)
            {
                seen[0] = incomingCount<Aim>(e) + incomingEntity<Aim>(e, 0u).id;
            }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("aims.xs", src)]);
        SpineIndexSlot aim = plan.Indexes.Single(i => i.Name == "Aim");
        Assert.That(aim.Kind, Is.EqualTo(ComponentIndexKind.Link));
        int build = plan.Doll1Steps.ToList().FindIndex(s => s.Name == SpineIndex.BuildStep("Aim"));
        int look = plan.Doll1Steps.ToList().FindIndex(s => s.Name == "Look__0");
        Assert.That(build, Is.GreaterThanOrEqualTo(0).And.LessThan(look));
        Assert.That(plan.Doll1Steps[build].Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void ARelationNothingLooksUpBuildsNoIndex() =>
        Assert.That(SpineBackend.CompileFrames([("quiet.xs", Buffs + "\nvoid Frame() { }")]).Indexes, Is.Empty);
}
