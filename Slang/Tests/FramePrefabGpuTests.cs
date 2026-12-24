using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// What an entity was made from, on the GPU: one number in its archetype's key (<see cref="SpineKinds"/>), so a filter,
/// <c>has</c>, <c>Count</c> and <c>Added</c> of a prefab hold for all that is built on it, however many prefabs there are.
/// </summary>
[TestFixture]
public sealed class FramePrefabGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Tree = """
        component Size { uint n; }
        tag Shown;
        prefab Card { Size(1u); }
        prefab Leaf : Card { Shown; }
        prefab Big : Leaf { Size(10u); }
        prefab Late : Card { }
        prefab Other { Size(100u); }
        singleton Panel : Card { Size(1000u); }
        singleton Game { uint frame; }
        singleton Probe
        {
            uint cards; uint leaves; uint notLeaves; uint neither; uint has; uint count; uint counted; uint added; uint addedLeaf; uint panel; uint bare; uint picked;
        }

        void Start() { Make(); }
        void Frame()
        {
            Tick();
            if (Game.frame == 1u) { More(); Pick(); }
            Cards(); Leaves(); NotLeaves(); Neither(); Has(); IsPanel(); Bare();
            Counts();
            if (Game.frame == 1u) { AddedCard(); AddedLeaf(); }
        }

        void Counts() { Probe.count = Count<Card>(); Probe.counted = Count<Leaf>(); }
        void Tick() { Game.frame++; Probe.cards = 0u; Probe.leaves = 0u; Probe.notLeaves = 0u; Probe.neither = 0u; Probe.has = 0u; Probe.panel = 0u; Probe.bare = 0u; }
        void Make() { cmd.Spawn(Card); cmd.Spawn(Leaf); cmd.Spawn(Big); cmd.Spawn(Late); cmd.Spawn(Other); cmd.Spawn(Size(5u)); }
        void More() { Entity e = cmd.Spawn(Big, Size(20u)); cmd.Remove(e, Shown); cmd.Spawn(Other); }
        [Threads(4)] void Pick(uint i) { if ((i & 1u) == 0u) cmd.Spawn(Late, Size(2u)); else cmd.Spawn(Other, Size(2u)); }
        void Cards(in Size s, Card) { Probe.cards += s.n; }
        void Leaves(in Size s, Leaf) { Probe.leaves += s.n; }
        void NotLeaves(in Size s, Card, !Leaf) { Probe.notLeaves += s.n; }
        void Neither(in Size s, !Leaf, !Other, !Panel) { Probe.neither += s.n; }
        void Has(Entity e, in Size s) { Probe.has += (has<Card>(e) ? 1u : 0u) + (has<Leaf>(e) ? 100u : 0u) + (has<Other>(e) ? 10000u : 0u); }
        void IsPanel(Entity e, Panel) { Probe.panel += 1u + (has<Card>(e) ? 10u : 0u); }
        void Bare(in Size s, !Card, !Other) { Probe.bare += s.n; }
        void AddedCard(Added<Card> a) { Probe.added++; }
        void AddedLeaf(Added<Leaf> a) { Probe.addedLeaf++; }
        """;

    [Test]
    public void AFilterOfAPrefabHoldsForWhatIsBuiltOnIt()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("tree.xs", Tree)]);
        Assert.That(plan.Tags.Select(t => t.Name), Does.Contain("Shown").And.Not.Contain("Card").And.Not.Contain("Panel"));
        FrameProbe.Play(plan, world =>
        {
            uint[] first = world.Run();
            Assert.That((first[7], first[8]), Is.EqualTo((8u, 3u)), "each as it was made, by Start and by the frame, the singleton too");
            uint[] p = world.Run();
            // Cards: Card 1, Leaf 1, Big 10, Late 1, Panel 1000, then Big 20 and two Lates of 2.
            Assert.That(p[..4], Is.EqualTo(new uint[] { 1037, 31, 1006, 1 + 1 + 4 + 5 }));
            Assert.That(p[4], Is.EqualTo(8u + 300u + 40000u), "eight cards, three of them leaves, and four others");
            Assert.That((p[5], p[6], p[9], p[10]), Is.EqualTo((8u, 3u, 11u, 5u)));
        });
    }

    [Test]
    public void AWorldHasMorePrefabsThanKinds()
    {
        const int Prefabs = 400;
        var text = new StringBuilder("component Size { uint n; }\nsingleton Probe { uint all; uint last; uint some; uint other; }\nprefab Base { Size(1u); }\nprefab Alone { Size(7u); }\n");
        for (int i = 0; i < Prefabs; i++)
            text.AppendLine($"prefab P{i} : {(i % 2 == 0 ? "Base" : $"P{i - 1}")} {{ }}");
        text.AppendLine("void Start() { Make(); }\nvoid Frame() { if (Probe.all == 0u) { All(); Last(); Some(); Other(); } }");
        text.AppendLine($"void Make() {{ cmd.Spawn(Alone); {string.Concat(Enumerable.Range(0, Prefabs).Where(i => i % 40 == 1 || i == Prefabs - 1).Select(i => $"cmd.Spawn(P{i}); "))}}}");
        text.AppendLine($"void All(in Size s, Base) {{ Probe.all += s.n; }}\nvoid Last(in Size s, P{Prefabs - 2}) {{ Probe.last += s.n; }}\nvoid Some(in Size s, P40) {{ Probe.some += s.n; }}\nvoid Other(in Size s, !Base) {{ Probe.other += s.n; }}");
        SpinePlan plan = SpineBackend.CompileFrames([("many.xs", text.ToString())]);
        Assert.That(plan.Prefabs, Has.Count.EqualTo(Prefabs + 2));
        Assert.That(plan.KindCount, Is.LessThan(32));
        Assert.That(FrameProbe.Run(plan, frames: 2)[..4], Is.EqualTo(new uint[] { 11, 1, 1, 7 }));
    }

    private static SpinePlan Edited(string prefabs, string spawn, string more = "") => SpineBackend.CompileFrames([("game.xs", $$"""
        component Size { uint n; }
        singleton Probe { uint cards; uint leaves; uint others; uint bare; }
        {{prefabs}}
        void Start() { Make(); }
        void Frame() { Zero(); {{more}} }
        void Make() { {{spawn}} }
        void Zero() { Probe.cards = 0u; Probe.leaves = 0u; Probe.others = 0u; Probe.bare = 0u; }
        """)]);

    [Test]
    public void AnEditKeepsWhatAnEntityWasMadeFrom()
    {
        SpinePlan before = Edited("prefab Card { Size(1u); }\nprefab Leaf : Card { }\nprefab Gone : Card { }\nprefab Other { Size(1u); }",
            "cmd.Spawn(Card); cmd.Spawn(Leaf); cmd.Spawn(Gone); cmd.Spawn(Other); cmd.Spawn(Size(1u));");
        // Every number moves, Gone is no more (its entities are Cards still), and Leaf is built on Other now.
        const string Look = "Cards(); Leaves(); Others(); Bare(); }\nvoid Cards(in Size s, Card) { Probe.cards++; }\nvoid Leaves(in Size s, Leaf) { Probe.leaves++; }\nvoid Others(in Size s, Other) { Probe.others++; }\nvoid Bare(in Size s, !Card, !Other) { Probe.bare++;";
        SpinePlan after = Edited("prefab New { Size(1u); }\nprefab Other { Size(1u); }\nprefab Leaf : Other { }\nprefab Card { Size(1u); }", "", Look);
        FrameProbe.Play(before, world =>
        {
            world.Run(2);
            world.World.Load(after, keep: true);
            Assert.That(world.Run(2)[..4], Is.EqualTo(new uint[] { 2, 1, 2, 1 }));
        });
    }

    [Test]
    public void MarksNestOrStandApart()
    {
        uint all = SpineKinds.Mark(2, 5), leaf = SpineKinds.Mark(3, 2), next = SpineKinds.Mark(7, 1), far = SpineKinds.Mark(20, 3);
        Assert.That(SpineKinds.Within([4u, 9u]), Is.EqualTo(SpineKinds.Every), "no prefab asked for");
        Assert.That(SpineKinds.Within([all, 4u, leaf]), Is.EqualTo(leaf));
        Assert.That(SpineKinds.Within([leaf, all]), Is.EqualTo(leaf));
        Assert.That(SpineKinds.Within([leaf, next]), Is.EqualTo(SpineKinds.Never));
        Assert.That(SpineKinds.Within([leaf, next, all]), Is.EqualTo(SpineKinds.Never));
        Assert.That(SpineKinds.Apart([far, leaf, 4u, next, all]), Is.EqualTo(new List<uint> { SpineKinds.Mark(2, 6), far }));
    }
}
