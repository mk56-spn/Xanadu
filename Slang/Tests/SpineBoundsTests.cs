using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using XSlang.Compiler;

namespace Xanadu.Slang.Tests;

/// <summary>An IDE build checks every index into a pool Buffer or a system's list, nested ones too; a game's doesn't.</summary>
[TestFixture]
public sealed class SpineBoundsTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Src = """
        pool Buffer cells[1] { type: uint, rows: 16 };

        uint cellAt(uint i) { return cells[i]; }

        system fill
            each i < 32u
        {
            list uint seen[8];
            seen[i % 9u] = cells[seen[0]
                + 1u];
            cells[i] = cellAt(i) + 1u;
        }
        """;

    [Test]
    public void AnIdeBuildChecksEveryIndex()
    {
        SpinePlan plan = SpineBackend.Compile([("cells.xs", Src)], guardLoops: true);
        Assert.That(plan.BoundsSites.Select(s => s.Line), Is.EqualTo(new[] { 3, 9, 9, 9, 11 }));
        Assert.That(plan.Outboxes.Single(o => o.Name == SpineBoundsHits.Outbox).Capacity, Is.EqualTo(10));
    }

    [Test]
    public void AGameBuildDoesnt()
    {
        SpinePlan plan = SpineBackend.Compile([("cells.xs", Src)]);
        Assert.That(plan.BoundsSites, Is.Empty);
        Assert.That(plan.Outboxes.Any(o => o.Name == SpineBoundsHits.Outbox), Is.False);
    }

    [Test]
    public void WhatIsWatchedOrdersNothing()
    {
        // Both systems count into the watch outboxes; only `after` orders them, never author order.
        const string order = """
            system late
                after early
                each i < 4u
            {
                list uint mine[4];
                for (uint k = 0u; k < 2u; k++) mine[i] = k;
            }

            system early
                each i < 4u
            {
                list uint theirs[4];
                for (uint k = 0u; k < 2u; k++) theirs[i] = k;
            }
            """;
        SpinePlan plan = SpineBackend.Compile([("order.xs", order)], guardLoops: true);
        Assert.That(plan.Doll1Steps.Select(s => s.Name).Where(n => n is "early" or "late"), Is.EqualTo(new[] { "early", "late" }));
    }

    [Test]
    public void TheRewriteWrapsTheIndexNestedFirstOutside()
    {
        var sites = new List<SpineSite>();
        var reach = new Dictionary<string, string> { ["a"] = "4", ["b"] = "b.count * b.rows" };
        string code = "x = a[b[i]] + c[2] + q.a[1];";
        Assert.That(SpineBounds.Rewrite(code, code, 0, "f.xs", reach, sites),
            Is.EqualTo("x = a[_spineAt(0u, uint(b[_spineAt(1u, uint(i), uint(b.count * b.rows))]), uint(4))] + c[2] + q.a[1];"));
    }

    [Test]
    public void DeclarationsMembersAndShadowedLocalsAreLeftAlone()
    {
        var sites = new List<SpineSite>();
        var reach = new Dictionary<string, string> { ["words"] = "words.count", ["colours"] = "22" };
        string decl = "struct S { uint4 words[8]; float4 colours[22]; };";
        Assert.That(SpineBounds.Rewrite(decl, decl, 0, "f.xs", reach, sites), Is.EqualTo(decl));

        string shadowed = "bool f(uint4 low, uint i) { uint4 words = low; return words[i] != 0u; }";
        Assert.That(SpineBounds.Rewrite(shadowed, shadowed, 0, "f.xs", reach, sites), Is.EqualTo(shadowed));

        string member = "uint f(S* p, uint i) { return p->words[i] + words[i]; }";
        Assert.That(SpineBounds.Rewrite(member, member, 0, "f.xs", reach, sites),
            Is.EqualTo("uint f(S* p, uint i) { return p->words[i] + words[_spineAt(0u, uint(i), uint(words.count))]; }"));
    }
}
