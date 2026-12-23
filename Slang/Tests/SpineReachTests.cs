using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using XSlang;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// An entry is found again by what it reaches (Docs/xslang/spine.md §9.6): an edit recompiles only the entries that
/// reach what it changed, and what an edit makes is what a cold compile makes.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.Self)]
public sealed class SpineReachTests
{
    private string _cache = "";

    [SetUp]
    public void FreshCache()
    {
        SpineBackend.LibraryPath = ShippedLibrary.Path;
        _cache = Path.Combine(Path.GetTempPath(), "xanadu-spine-reach-test-" + Guid.NewGuid().ToString("N"));
        FlowCache.Use(_cache);
    }

    [TearDown]
    public void DropTheCache()
    {
        FlowCache.Share();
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

    /// <summary>How many entries the last compile had to compile, of those no compile before it did.</summary>
    private int Compiled(HashSet<string> before) => Files("*.spv").Except(before).Count();

    [Test]
    public void AConstantEditRecompilesOnlyTheEntriesThatReachIt()
    {
        SpinePlan before = Compile(B("2.0"));
        HashSet<string> spirv = Files("*.spv");

        SpinePlan after = Compile(B("3.0"));

        Assert.That(Compiled(spirv), Is.EqualTo(1));
        Assert.That(Spirv(after, "a_move"), Is.EqualTo(Spirv(before, "a_move")));
        Assert.That(Spirv(after, "b_push"), Is.Not.EqualTo(Spirv(before, "b_push")));
    }

    [Test]
    public void AnEditThatChangesNoCodeRecompilesNothing()
    {
        Compile(B("2.0"));
        HashSet<string> spirv = Files("*.spv");
        Compile("// Lines and comments,\n\n// all moving what is under them.\n" + B("2.0").Replace("p.at += ", "p.at  +=  /* faster */ "));
        Assert.That(Compiled(spirv), Is.Zero);
    }

    [Test]
    public void AHelperRecompilesOnlyItsCallers()
    {
        const string other = "system b_other each entity e (inout Vel v) { v.v = drag(v.v); }";
        string With(string by) => B("2.0", $"float2 drag(float2 v) {{ return slow(v) * 0.5; }}\nfloat2 slow(float2 v) {{ return v * {by}; }}\n{other}");
        SpinePlan before = Compile(With("0.9"));
        HashSet<string> spirv = Files("*.spv");
        SpinePlan after = Compile(With("0.8"));
        Assert.That(Compiled(spirv), Is.EqualTo(1));
        Assert.That(Spirv(after, "b_other"), Is.Not.EqualTo(Spirv(before, "b_other")));
    }

    [Test]
    public void AMistakeNothingCallsIsStillAProblemOnItsLine()
    {
        Exception problem = Assert.Catch(() => Compile(B("2.0", "float2 unused(float2 v) { return v * nowhere; }")))!;
        Assert.That(problem.Message, Does.Contain("nowhere").And.Contain("b/n.xs"));
    }

    /// <summary>An operator is used without its name being said, so what nothing calls gets them all too.</summary>
    [Test]
    public void WhatNothingCallsMayCompareEntities() =>
        Assert.DoesNotThrow(() => Compile(B("2.0", "bool same(Entity one, Entity other) { return one == other; }")));

    /// <summary>
    /// A library's code names no number of the plan it is in (kinds, columns, steps, loops watched): a game with its own
    /// before it takes the library's programs as another game left them, and they are what it would have compiled itself.
    /// </summary>
    [Test]
    public void AnotherGameTakesTheLibrarysPrograms([Values] bool watched)
    {
        const string library = """
            module a.m;
            public component Pos { float2 at; uint steps; }
            system a_move each entity e (inout Pos p) { for (uint i = 0u; i < p.steps; i++) { p.at += float2(1.0, 0.0); } }
            """;
        const string own = """
            module b.n;
            use a.m;
            component Early { float4 a; }
            component Late { uint n; }
            system b_first each entity e (inout Early v) { for (uint i = 0u; i < 3u; i++) { v.a *= v.a; } }
            system b_second each entity e (inout Late l, in Pos p) { l.n += p.steps; }
            """;
        SpinePlan Game(string a) => SpineBackend.Compile([("a/m.xs", a), ("r/main.xs", "module r.main;\nuse a.m;\n")], guardLoops: watched, packages: [Packages[0], new("r", ["a"], "r/package.xsp")]);
        SpinePlan Another() => SpineBackend.Compile([("a/m.xs", library), ("b/n.xs", own), ("r/main.xs", Root)], guardLoops: watched, packages: Packages);
        (SpinePlan Plan, int Compiled) After(string a)
        {
            DropTheCache();
            FreshCache();
            Game(a);
            HashSet<string> spirv = Files("*.spv");
            SpinePlan plan = Another();
            return (plan, Compiled(spirv));
        }

        (SpinePlan shared, int few) = After(library);
        (SpinePlan compiled, int more) = After(library.Replace("1.0", "2.0"));

        Assert.That(more, Is.EqualTo(few + 1));
        Assert.That(Spirv(shared, "a_move"), Is.EqualTo(Spirv(compiled, "a_move")));
    }

    /// <summary>
    /// Two steps of the same code under different names each keep what is numbered by the step: its row of the dispatch
    /// sizes, its watched loops. So they do when their code comes from the cache.
    /// </summary>
    [Test]
    public void StepsOfTheSameCodeKeepTheirOwnNumbers()
    {
        const string source = """
            indexed component Lane { uint index; }
            singleton Probe { uint turns; }
            void Start() { cmd.Spawn(Lane(1u)); }
            void Frame() { One(); Two(); }
            [Where(Lane == 1u)] void One(in Lane l) { for (uint i = 0u; i < l.index; i++) { Probe.turns++; } }
            [Where(Lane == 1u)] void Two(in Lane l) { for (uint i = 0u; i < l.index; i++) { Probe.turns++; } }
            """;
        SpinePlan compiled = SpineBackend.CompileFrames([("two.xs", source)], watch: true);
        SpinePlan found = SpineBackend.CompileFrames([("two.xs", source + "\nuint twice(uint of) { return 2u * of; }")], watch: true);

        foreach (SpinePlan plan in (SpinePlan[])[compiled, found])
        {
            (Doll1Step one, Doll1Step two) = (plan.Doll1Steps.Single(s => s.Name == "One__0"), plan.Doll1Steps.Single(s => s.Name == "Two__0"));
            Assert.That(one.Args!.Spirv, Is.Not.EqualTo(two.Args!.Spirv), "each writes its own row");
            Assert.That(one.Shader.Spirv, Is.Not.EqualTo(two.Shader.Spirv), "each says its own loop");
        }
    }

    [Test]
    public void EditStepStaysCachedAcrossAPackageConstantEdit()
    {
        SpinePlan before = SpineBackend.Compile([("a/m.xs", A), ("b/n.xs", B("2.0")), ("r/main.xs", Root)], guardLoops: true, packages: Packages);
        HashSet<string> spirv = Files("*.spv");

        SpinePlan after = SpineBackend.Compile([("a/m.xs", A), ("b/n.xs", B("3.0")), ("r/main.xs", Root)], guardLoops: true, packages: Packages);

        // Only b_push recompiles; the IDE's edit step and pick step reach no code of b's.
        Assert.That(Files("*.spv").Except(spirv).Count(), Is.EqualTo(1));
        Assert.That(Spirv(after, SpineEdits.Step), Is.EqualTo(Spirv(before, SpineEdits.Step)));
        Assert.That(Spirv(after, "b_push"), Is.Not.EqualTo(Spirv(before, "b_push")));
    }

    [Test]
    public void ANewComponentRenumbersThePlanAndMatchesAColdCompile()
    {
        Compile(B("2.0"));

        // A component and a tag in b: the plan's kinds and slots move.
        string edited = B("2.0", "public component Mass { float m; float4 tint; }\ntag Heavy;\nsystem b_weigh each entity e (inout Mass m) { m.m += 1.0; }");
        SpinePlan incremental = Compile(edited);
        Assert.That(incremental.Components.Select(c => c.Name), Does.Contain("Mass"));

        FlowCache.Use(_cache + "-cold");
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
