using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using XSlang;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Packages compiled to their own precompiled modules (Docs/xslang/spine.md §2.1, phase 2): an edit to one package
/// rebuilds only its modules and recompiles only its entries, and what an edit makes is what a cold compile makes.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SpinePackageModulesTests
{
    private string _cache = "";

    [SetUp]
    public void FreshCache()
    {
        SpineBackend.LibraryPath = ShippedLibrary.Path;
        _cache = Path.Combine(Path.GetTempPath(), "xanadu-spine-units-test-" + Guid.NewGuid().ToString("N"));
        SlangShaders.CacheFolder = _cache;
    }

    [TearDown]
    public void DropTheCache()
    {
        SlangShaders.CacheFolder = ShippedLibrary.RunCache;
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
    }

    private static readonly PackageManifest[] Packages =
    [
        new("a", [], "a/package.xsp"), new("b", ["a"], "b/package.xsp"), new("r", ["a", "b"], "r/package.xsp"),
    ];

    private const string A = """
        module a.m;
        public component Pos { float2 at; }
        public float2 nudge(float2 p) { return p + float2(1.0, 0.0); }
        system a_move each entity e (inout Pos p) { p.at = nudge(p.at); }
        """;

    private const string Root = "module r.main;\nuse a.m;\nuse b.n;\n";

    private static string B(string speed, string extra = "") => $$"""
        module b.n;
        use a.m;
        const float Speed = {{speed}};
        public component Vel { float2 v; }
        {{extra}}
        system b_push each entity e (inout Pos p, in Vel v) { p.at += v.v * Speed; }
        """;

    private static SpinePlan Compile(string b) =>
        SpineBackend.Compile([("a/m.xs", A), ("b/n.xs", b), ("r/main.xs", Root)], packages: Packages);

    private HashSet<string> Files(string pattern) =>
        [.. Directory.EnumerateFiles(_cache, pattern, SearchOption.AllDirectories).Select(Path.GetFileName).OfType<string>()];

    private static byte[] Spirv(SpinePlan plan, string step) => plan.OwnSteps().Single(s => s.Name == step).Shader.Spirv;

    [Test]
    public void AConstantEditRebuildsOnlyItsPackagesFunctionsAndEntries()
    {
        SpinePlan before = Compile(B("2.0"));
        HashSet<string> modules = Files("*.slang-module"), spirv = Files("*.spv");
        Assert.That(modules, Has.Some.StartsWith("su_a_d_").And.Some.StartsWith("su_b_d_"));

        SpinePlan after = Compile(B("3.0"));

        // Only b's functions module is new: a's modules, b's declarations and the root's (it has none) are found again.
        List<string> built = [.. Files("*.slang-module").Except(modules)];
        Assert.That(built, Has.Count.EqualTo(1), () => "Built: " + string.Join(", ", built));
        Assert.That(built[0], Does.StartWith("su_b_").And.Not.StartWith("su_b_d_"));
        // Only b's system recompiles: a's, and the plan's own passes, which see b's declarations alone, are cache hits.
        Assert.That(Files("*.spv").Except(spirv).Count(), Is.EqualTo(1));
        Assert.That(Spirv(after, "a_move"), Is.EqualTo(Spirv(before, "a_move")));
        Assert.That(Spirv(after, "b_push"), Is.Not.EqualTo(Spirv(before, "b_push")));
    }

    [Test]
    public void EditStepStaysCachedAcrossAPackageConstantEdit()
    {
        SpinePlan before = SpineBackend.Compile([("a/m.xs", A), ("b/n.xs", B("2.0")), ("r/main.xs", Root)], guardLoops: true, packages: Packages);
        HashSet<string> spirv = Files("*.spv");

        SpinePlan after = SpineBackend.Compile([("a/m.xs", A), ("b/n.xs", B("3.0")), ("r/main.xs", Root)], guardLoops: true, packages: Packages);

        // Only b_push recompiles; the IDE's edit step and pick step compile in the plan's batch and stay cached.
        Assert.That(Files("*.spv").Except(spirv).Count(), Is.EqualTo(1));
        Assert.That(Spirv(after, SpineEdits.Step), Is.EqualTo(Spirv(before, SpineEdits.Step)));
        Assert.That(Spirv(after, "b_push"), Is.Not.EqualTo(Spirv(before, "b_push")));
    }

    [Test]
    public void ANewComponentRenumbersThePlanAndMatchesAColdCompile()
    {
        Compile(B("2.0"));
        HashSet<string> modules = Files("*.slang-module");

        // A component and a tag in b: the plan's kinds and slots move, a's modules stay as they were.
        string edited = B("2.0", "public component Mass { float m; float4 tint; }\ntag Heavy;\nsystem b_weigh each entity e (inout Mass m) { m.m += 1.0; }");
        SpinePlan incremental = Compile(edited);
        Assert.That(Files("*.slang-module").Except(modules), Has.None.StartsWith("su_a_"));
        Assert.That(incremental.Components.Select(c => c.Name), Does.Contain("Mass"));

        SlangShaders.CacheFolder = _cache + "-cold";
        try
        {
            SpinePlan cold = Compile(edited);
            foreach (string step in new[] { "a_move", "b_push", "b_weigh" })
                Assert.That(Spirv(incremental, step), Is.EqualTo(Spirv(cold, step)), step);
            Assert.That(incremental.Playback.Spirv, Is.EqualTo(cold.Playback.Spirv));
            Assert.That(incremental.Components.Select(c => (c.Name, c.Kind, c.Stride)), Is.EqualTo(cold.Components.Select(c => (c.Name, c.Kind, c.Stride))));
        }
        finally
        {
            if (Directory.Exists(_cache + "-cold"))
                Directory.Delete(_cache + "-cold", recursive: true);
        }
    }
}
