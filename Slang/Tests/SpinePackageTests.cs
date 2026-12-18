using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using XSlang;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Package-compiled Spine programs: masked emitted names, readable plan names, and same-named internals.</summary>
[TestFixture]
public sealed class SpinePackageTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void SameNamedInternalsOfTwoPackagesCompileAndShowReadableNames()
    {
        const string a = """
            module a.m;
            component Spark { float x; }
            system a_tick each entity e (inout Spark s) { s.x = 1.0; }
            """;
        const string b = """
            module b.n;
            component Spark { float y; }
            system b_tick each entity e (inout Spark s) { s.y = 2.0; }
            """;
        const string root = "module r.main;\nuse a.m;\nuse b.n;\n";
        PackageManifest[] packages =
        [
            new("a", [], "a/package.xsp"), new("b", [], "b/package.xsp"), new("r", ["a", "b"], "r/package.xsp"),
        ];

        SpinePlan plan = SpineBackend.Compile(
            [("a/m.xs", a), ("b/n.xs", b), ("r/main.xs", root)], packages: packages);

        Assert.That(plan.Components.Select(c => c.Name), Does.Contain("a.m.Spark").And.Contain("b.n.Spark"));
        Assert.That(plan.Components.Select(c => c.Name), Does.Not.Contain("_xsp_a__Spark"));
        Assert.That(plan.OwnSteps().Select(s => s.Name), Is.EquivalentTo(new[] { "a_tick", "b_tick" }));
        Assert.That(plan.OwnSteps().Select(s => s.Shader.Spirv.Length), Has.All.GreaterThan(20));
    }

    [Test]
    public void AnInternalUsedAcrossPackagesIsAnErrorWithReadableNames()
    {
        const string a = "module a.m;\ncomponent Secret { float x; }\n";
        const string b = "module b.n;\nuse a.m;\nsystem s each entity e (in Secret x) { }\n";
        PackageManifest[] packages = [new("a", [], "a/package.xsp"), new("b", ["a"], "b/package.xsp")];
        var error = Assert.Throws<XsError>(() => SpineBackend.Compile([("a/m.xs", a), ("b/n.xs", b)], packages: packages));
        Assert.That(error!.Message, Does.Contain("Secret is internal to package a").And.Not.Contain("_xsp_"));
    }

    [Test]
    public void AComponentMayShareALibraryShapesName()
    {
        const string src = """
            module r.main;
            import xanadu.art;
            component Spike { float x; }
            system s each entity e (inout Spike sp) { sp.x = Spike(10.0, 20.0).distance(float2(0.0, 0.0)); }
            """;
        PackageManifest[] packages = [new("r", [], "r/package.xsp")];
        SpinePlan plan = SpineBackend.Compile([("r/main.xs", src)], packages: packages);
        Assert.That(plan.Components.Select(c => c.Name), Does.Contain("Spike"));
        Assert.That(plan.OwnSteps().Single(s => s.Name == "s").Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void APublicClashCompilesWhenQualified()
    {
        const string a = """
            module a.m;
            public component Thing { float x; }
            system a_tick each entity e (inout Thing t) { t.x = 1.0; }
            """;
        const string b = """
            module b.n;
            public component Thing { float y; }
            system b_tick each entity e (inout Thing t) { t.y = 2.0; }
            """;
        const string root = """
            module r.main;
            use a.m as am;
            use b.n;
            system r_tick each entity e (inout am.Thing t, in b.n.Thing u) { t.x += u.y; }
            """;
        PackageManifest[] packages =
        [
            new("a", [], "a/package.xsp"), new("b", [], "b/package.xsp"), new("r", ["a", "b"], "r/package.xsp"),
        ];

        SpinePlan plan = SpineBackend.Compile(
            [("a/m.xs", a), ("b/n.xs", b), ("r/main.xs", root)], packages: packages);

        Assert.That(plan.Components.Select(c => c.Name), Does.Contain("a.m.Thing").And.Contain("b.n.Thing"));
        Assert.That(plan.OwnSteps().Single(s => s.Name == "r_tick").Shader.Spirv.Length, Is.GreaterThan(20));
        Assert.That(plan.Uses["r_tick"].Reads, Does.Contain("b.n.Thing"));
        Assert.That(plan.Uses["r_tick"].Writes, Does.Contain("a.m.Thing"));
    }
}
