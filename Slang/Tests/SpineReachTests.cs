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

    private const string A = """
        module a.m;
        public component Pos { float2 at; }
        public float2 nudge(float2 p) { return p + float2(1.0, 0.0); }
        public void Run() { Move(); }
        void Move(ref Pos p) { p.at = nudge(p.at); }
        """;

    private const string Root = "module r.main;\nusing a.m as a;\nusing b.n as b;\nvoid Frame() { a.Run(); b.Run(); }\n";

    private static string B(string speed, string extra = "", string calls = "") => $$"""
        module b.n;
        using a.m;
        const float Speed = {{speed}};
        public component Vel { float2 v; }
        {{extra}}
        public void Run() { Push(); {{calls}} }
        void Push(ref Pos p, in Vel v) { p.at += v.v * Speed; }
        """;

    private static SpinePlan Compile(string b) =>
        SpineBackend.CompileFrames([("a/m.xs", A), ("b/n.xs", b), ("r/main.xs", Root)]);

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
        Assert.That(Spirv(after, "Move__0"), Is.EqualTo(Spirv(before, "Move__0")));
        Assert.That(Spirv(after, "Push__0"), Is.Not.EqualTo(Spirv(before, "Push__0")));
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
        const string other = "void Other(ref Vel v) { v.v = drag(v.v); }";
        string With(string by) => B("2.0", $"float2 drag(float2 v) {{ return slow(v) * 0.5; }}\nfloat2 slow(float2 v) {{ return v * {by}; }}\n{other}", "Other();");
        SpinePlan before = Compile(With("0.9"));
        HashSet<string> spirv = Files("*.spv");
        SpinePlan after = Compile(With("0.8"));
        Assert.That(Compiled(spirv), Is.EqualTo(1));
        Assert.That(Spirv(after, "Other__0"), Is.Not.EqualTo(Spirv(before, "Other__0")));
    }

    /// <summary>An operator is used without its name being said, so what nothing calls gets them all too.</summary>
    [Test]
    public void WhatNothingCallsMayCompareEntities() =>
        Assert.DoesNotThrow(() => Compile(B("2.0", "bool same(Entity one, Entity other, float by) { return one == other && by > 0; }")));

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
            public void Run() { Move(); }
            void Move(ref Pos p) { for (uint i = 0u; i < p.steps; i++) { p.at += float2(1.0, 0.0); } }
            """;
        const string own = """
            module b.n;
            using a.m;
            component Early { float4 a; }
            component Late { uint n; }
            public void Run() { First(); Second(); }
            void First(ref Early v) { for (uint i = 0u; i < 3u; i++) { v.a *= v.a; } }
            void Second(ref Late l, in Pos p) { l.n += p.steps; }
            """;
        SpinePlan Game(string a) => SpineBackend.CompileFrames([("a/m.xs", a), ("r/main.xs", "module r.main;\nusing a.m as a;\nvoid Frame() { a.Run(); }\n")], watch: watched);
        SpinePlan Another() => SpineBackend.CompileFrames([("a/m.xs", library), ("b/n.xs", own), ("r/main.xs", Root)], watch: watched);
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
        Assert.That(Spirv(shared, "Move__0"), Is.EqualTo(Spirv(compiled, "Move__0")));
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
    public void EditStepStaysCachedAcrossAModulesConstantEdit()
    {
        SpinePlan before = SpineBackend.CompileFrames([("a/m.xs", A), ("b/n.xs", B("2.0")), ("r/main.xs", Root)], watch: true);
        HashSet<string> spirv = Files("*.spv");

        SpinePlan after = SpineBackend.CompileFrames([("a/m.xs", A), ("b/n.xs", B("3.0")), ("r/main.xs", Root)], watch: true);

        // Only b_push recompiles; the IDE's edit step and pick step reach no code of b's.
        Assert.That(Files("*.spv").Except(spirv).Count(), Is.EqualTo(1));
        Assert.That(Spirv(after, SpineEdits.Step), Is.EqualTo(Spirv(before, SpineEdits.Step)));
        Assert.That(Spirv(after, "Push__0"), Is.Not.EqualTo(Spirv(before, "Push__0")));
    }

    [Test]
    public void ANewComponentRenumbersThePlanAndMatchesAColdCompile()
    {
        Compile(B("2.0"));

        // A component and a tag in b: the plan's kinds and slots move.
        string edited = B("2.0", "public component Mass { float m; float4 tint; }\ntag Heavy;\nvoid Weigh(ref Mass m) { m.m += 1.0; }", "Weigh();");
        SpinePlan incremental = Compile(edited);
        Assert.That(incremental.Components.Select(c => c.Name), Does.Contain("Mass"));

        FlowCache.Use(_cache + "-cold");
        try
        {
            SpinePlan cold = Compile(edited);
            foreach (string step in new[] { "Move__0", "Push__0", "Weigh__0" })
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
