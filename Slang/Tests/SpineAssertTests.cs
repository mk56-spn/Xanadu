using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using XSlang.Compiler;

namespace Xanadu.Slang.Tests;

/// <summary>Asserts are checked in the IDE's builds, two outbox words a site, and gone from a game's.</summary>
[TestFixture]
public sealed class SpineAssertTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Src = """
        component Heat { float h; }

        float cooled(float x) { assert(x >= 0.0); return x * 0.5; }

        void Frame() { Cool(); }
        void Cool(ref Heat heat)
        {
            assert(heat.h < 1000.0 && (heat.h == heat.h));
            heat.h = cooled(heat.h);
        }
        """;

    [Test]
    public void AnIdeBuildChecksEveryAssert()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("heat.xs", Src)], watch: true);
        Assert.That(plan.AssertSites, Is.EqualTo(new[] { new SpineSite("heat.xs", 3), new SpineSite("heat.xs", 8) }));
        Assert.That(plan.Outboxes.Single(o => o.Name == SpineAssertHits.Outbox).Capacity, Is.EqualTo(4));
    }

    [Test]
    public void AGameBuildDropsThem()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("heat.xs", Src)]);
        Assert.That(plan.AssertSites, Is.Empty);
        Assert.That(plan.Outboxes.Any(o => o.Name == SpineAssertHits.Outbox), Is.False);
    }

    [Test]
    public void TheRewriteKeepsTheConditionWhole()
    {
        var sites = new List<SpineSite>();
        string code = "assert(f(a, b) > 0); // assert(no)\nx = 1;";
        Assert.That(SpineAsserts.Rewrite(code, code, 0, "f.xs", sites), Is.EqualTo("_spineAssert(0u, bool(f(a, b) > 0)); // assert(no)\nx = 1;"));
        Assert.That(SpineAsserts.Rewrite(code, code, 0, "f.xs", null), Is.EqualTo("; // assert(no)\nx = 1;"));
    }

    [Test]
    public void FailuresReadAsSitesThreadsAndTheFirstEntity()
    {
        SpineSite[] sites = [new("a.xs", 1), new("a.xs", 2)];
        var hits = SpineAssertHits.Read(sites, [0, 0, 3, 41]);
        Assert.That(hits.Single(), Is.EqualTo((sites[1], 3u, (uint?)40u)));
    }
}
