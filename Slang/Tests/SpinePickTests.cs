using System;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>The IDE's builds carry the pick; what comes back orders the entities on top first and reads as fields.</summary>
[TestFixture]
public sealed class SpinePickTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Src = """
        component Speck { float2 at; uint count; int delta; }
        tag Odd;
        void Start() { Make(); }
        void Make() { cmd.Spawn(Speck(float2(1.0, 2.0), 0, 0), Odd); }
        void Frame() { }
        """;

    [Test]
    public void OnlyAWatchedBuildPicks()
    {
        Assert.That(SpineBackend.CompileFrames([("pick.xs", Src)], watch: true).Outboxes.Select(o => o.Name), Does.Contain(SpinePick.Picked).And.Contain(SpinePick.Rows));
        Assert.That(SpineBackend.CompileFrames([("pick.xs", Src)]).Outboxes.Select(o => o.Name), Does.Not.Contain(SpinePick.Picked));
    }

    [Test]
    public void OrderedLooksNoOpaqueOneHidesComeFirst()
    {
        // (id + 1, depth, order, opaque): 10 opaque near, 20 ordered in front of it painted early, 30 ordered in front
        // painted last, 40 ordered behind the opaque one.
        uint near = BitConverter.SingleToUInt32Bits(0.5f), far = BitConverter.SingleToUInt32Bits(0.9f), front = BitConverter.SingleToUInt32Bits(0.2f);
        uint[] words = [11, near, 10, 1, 21, front, 2, 0, 31, front, 7, 0, 41, far, 9, 0];
        Assert.That(SpinePick.Under(words), Is.EqualTo(new uint[] { 30, 20, 10, 40 }));
    }

    [Test]
    public void RowsReadAsFieldsAndTags()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("pick.xs", Src)], watch: true);
        SpineComponentSlot speck = plan.Components.Single(c => c.Name == "Speck");
        int keyWords = plan.World.KeyWords, at = 2 + keyWords;
        foreach (SpineComponentSlot c in plan.Components.OrderBy(c => c.Kind).TakeWhile(c => c.Kind < speck.Kind))
            at += ((c.Stride + 15) & ~15) / 4;
        uint[] words = new uint[SpinePick.RowWords];
        words[0] = 1;
        words[1] = 3;
        int odd = plan.Tags.Single(t => t.Name == "Odd").Kind;
        words[2 + speck.Kind / 32] |= 1u << (speck.Kind % 32);
        words[2 + odd / 32] |= 1u << (odd % 32);
        words[at + speck.Fields["at"].Offset / 4] = BitConverter.SingleToUInt32Bits(1.5f);
        words[at + speck.Fields["count"].Offset / 4] = 7;
        words[at + speck.Fields["delta"].Offset / 4] = unchecked((uint)-5);

        SpinePicked picked = SpinePick.Read(plan, words)!;
        Assert.That(picked.Revision, Is.EqualTo(3u));
        Assert.That(picked.Tags, Is.EqualTo(new[] { "Odd" }));
        Assert.That(picked.Components.Single().Fields.Select(f => (f.Name, f.Text)), Is.EqualTo(new[] { ("at", "(1.5, 0)"), ("count", "7"), ("delta", "-5") }));
        Assert.That(picked.Components.Single().Fields[1].Numbers, Is.EqualTo(new[] { 7f }));
        Assert.That(picked.Components.Single().Fields[1].Whole, Is.True);
        Assert.That(picked.Components.Single().Fields[1].Signed, Is.False);
        Assert.That(picked.Components.Single().Fields[2].Numbers, Is.EqualTo(new[] { -5f }));
        Assert.That(picked.Components.Single().Fields[2].Whole, Is.True);
        Assert.That(picked.Components.Single().Fields[2].Signed, Is.True);
    }

    private const string Relations = """
        relation Buff by kind { uint kind; float left; }
        relation Aim[16] by target { Entity target; float speed; }
        tag Holder;
        void Start() { Make(); }
        [Threads(2)] void Make(uint i) { Entity p = cmd.Spawn(Holder, Buff(1, 2.5)); cmd.SpawnChild(p, Holder); }
        void Frame() { }
        """;

    [Test]
    public void InspectCopiesRelationsAndTheTree()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("rel.xs", Relations)], watch: true);
        SpineRelationSlot buff = plan.Relations.Single(r => r.Name == "Buff");
        SpineRelationSlot aim = plan.Relations.Single(r => r.Name == "Aim");
        Assert.That(buff.Fields.Keys, Is.EquivalentTo(new[] { "kind", "left" }));
        Assert.That(aim.Fields.Keys, Is.EquivalentTo(new[] { "target", "speed" }));
        Assert.That(aim.Link, Is.True);

        uint[] words = new uint[SpinePick.RowWords];
        words[0] = 1;
        words[1] = 2;
        int at = 2 + plan.World.KeyWords;
        foreach (SpineComponentSlot c in plan.Components.OrderBy(c => c.Kind))
            at += ((c.Stride + 15) & ~15) / 4;
        words[at++] = 0x50494B32u;
        words[at++] = 4; // parent id 3
        words[at++] = 2; // two children
        words[at++] = 1; // one copied
        words[at++] = 7;
        int vwords = ((aim.Stride - 4) + 3) / 4;
        words[at++] = 1; words[at++] = 1; words[at++] = (uint)valueWords(buff);
        words[at++] = 3;
        words[at + buff.Fields["kind"].Offset / 4] = 3;
        words[at + buff.Fields["left"].Offset / 4] = BitConverter.SingleToUInt32Bits(1.5f);
        at += valueWords(buff);
        words[at++] = 1; words[at++] = 1; words[at++] = (uint)vwords;
        words[at++] = 9;
        words[at + aim.Fields["target"].Offset / 4] = 9;
        words[at + aim.Fields["speed"].Offset / 4] = BitConverter.SingleToUInt32Bits(0.25f);

        SpinePicked picked = SpinePick.Read(plan, words)!;
        Assert.That(picked.Parent, Is.EqualTo(3u));
        Assert.That(picked.Children, Is.EqualTo(new[] { 7u }));
        Assert.That(picked.ChildTotal, Is.EqualTo(2));
        Assert.That(picked.Relations.Select(r => (r.Name, r.KeyType, r.Key, r.Link)), Is.EqualTo(new[] { ("Buff", "uint", 3u, false), ("Aim", "Entity", 9u, true) }));
        Assert.That(picked.Relations[0].Fields.Select(f => (f.Name, f.Text)), Is.EqualTo(new[] { ("left", "1.5") }));
        Assert.That(picked.Relations[1].Fields.Select(f => (f.Name, f.Text)), Is.EqualTo(new[] { ("speed", "0.25") }));

        static int valueWords(SpineRelationSlot r) => r.Fields.Values.Max(f => (f.Offset + f.Size + 3) / 4);
    }
}
