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
        system make each i < 1u { let e = spawn; add Speck(at: float2(1.0, 2.0)) to e; add Odd to e; }
        """;

    [Test]
    public void OnlyAGuardedBuildPicks()
    {
        Assert.That(SpineBackend.Compile([("pick.xs", Src)], guardLoops: true).Outboxes.Select(o => o.Name), Does.Contain(SpinePick.Picked).And.Contain(SpinePick.Rows));
        Assert.That(SpineBackend.Compile([("pick.xs", Src)]).Outboxes.Select(o => o.Name), Does.Not.Contain(SpinePick.Picked));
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
        SpinePlan plan = SpineBackend.Compile([("pick.xs", Src)], guardLoops: true);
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
}
