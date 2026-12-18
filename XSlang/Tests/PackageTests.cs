using System.Linq;
using NUnit.Framework;
using XSlang.Compiler;

namespace XSlang.Tests;

/// <summary>Packages: manifests, visibility, qualification and per-package mangling of a packaged program.</summary>
[TestFixture]
public sealed class PackageTests
{
    private static readonly PackageManifest A = new("a", [], "a/package.xsp");
    private static readonly PackageManifest B = new("b", ["a"], "b/package.xsp");

    private static CompileResult Front(params (string Label, string Text)[] files)
    {
        var packages = new System.Collections.Generic.List<PackageManifest> { A, B };
        if (files.Any(f => f.Text.Contains("module r.")))
            packages.Add(new PackageManifest("r", ["a", "b"], "r/package.xsp"));
        return SpineCompiler.CompileFrontEnd(files, packages: packages);
    }

    [Test]
    public void AManifestIsRead()
    {
        PackageManifest manifest = PackageManifests.Parse("// hi\npackage game.swarm; uses engine, ui;\n", "p.xsp");
        Assert.That((manifest.Name, manifest.Uses), Is.EqualTo(("game.swarm", new[] { "engine", "ui" })));
    }

    [Test]
    public void ACycleInTheManifestsIsAnErrorNamingIt()
    {
        PackageManifest x = new("x", ["y"], "x/package.xsp");
        PackageManifest y = new("y", ["x"], "y/package.xsp");
        CompileResult result = SpineCompiler.CompileFrontEnd([("x/m.xs", "module x.m;\n")], packages: [x, y]);
        Assert.That(result.Success, Is.False);
        Assert.That(result.Problems.Select(p => p.Problem).Single(), Does.Contain("cycle").And.Contain("x").And.Contain("y"));
    }

    [Test]
    public void UsingAModuleOfAnUndeclaredPackageIsAnError()
    {
        CompileResult result = SpineCompiler.CompileFrontEnd(
            [("a/m.xs", "module a.m;\nuse b.n;\n"), ("b/n.xs", "module b.n;\npublic component B { float x; }\n")],
            packages: [new("a", [], "a/package.xsp"), new("b", [], "b/package.xsp")]);
        Assert.That(result.Success, Is.False);
        Assert.That(result.Problems.Select(p => p.Problem), Has.Some.Contains("doesn't declare a dependency on b"));
    }

    [Test]
    public void HelpersOverloadAcrossFilesOfOnePackageButComponentsDont()
    {
        CompileResult helpers = Front(
            ("a/m.xs", "module a.m;\nfloat along(float2 v) { return v.x; }\n"),
            ("a/n.xs", "module a.n;\nfloat2 along(float2 v, float s) { return v * s; }\n"));
        Assert.That(helpers.Problems.Select(p => p.Problem), Has.None.Contains("declared twice"));
        CompileResult components = Front(
            ("a/m.xs", "module a.m;\ncomponent Thing { float x; }\n"),
            ("a/n.xs", "module a.n;\ncomponent Thing { float y; }\n"));
        Assert.That(components.Problems.Select(p => p.Problem), Has.Some.Contains("Thing is declared twice in package a"));
    }

    [Test]
    public void AnInternalIsNotVisibleInAnotherPackage()
    {
        CompileResult result = SpineCompiler.CompileFrontEnd(
            [
                ("a/m.xs", "module a.m;\ncomponent Thing { float x; }\n"),
                ("b/n.xs", "module b.n;\nuse a.m;\nsystem s each entity e (in Thing t) { }\n"),
            ],
            packages: [new("a", [], "a/package.xsp"), new("b", ["a"], "b/package.xsp")]);
        Assert.That(result.Success, Is.False);
        Assert.That(result.Problems.Select(p => p.Problem), Has.Some.Contains("internal to package a"));
    }

    [Test]
    public void APublicClashIsAnErrorAtTheUseAndQualifies()
    {
        const string a = "module a.m;\npublic component Thing { float x; }\n";
        const string b = "module b.n;\npublic component Thing { float y; }\n";
        const string unclear = "module r.main;\nuse a.m;\nuse b.n;\nsystem s each entity e (in Thing t) { }\n";
        CompileResult clash = Front(("a/m.xs", a), ("b/n.xs", b), ("r/main.xs", unclear));
        Assert.That(clash.Success, Is.False);
        Assert.That(clash.Problems.Select(p => p.Problem), Has.Some.Contains("ambiguous").And.Contains("a.m").And.Contains("b.n"));

        const string alias = "module r.main;\nuse a.m as am;\nuse b.n;\nsystem s each entity e (in am.Thing t, in b.n.Thing u) { }\n";
        CompileResult qualified = Front(("a/m.xs", a), ("b/n.xs", b), ("r/main.xs", alias));
        Assert.That(qualified.Success, Is.True, string.Join("\n", qualified.Problems));
        Assert.That(qualified.Ir!.Names.Values.Count(n => n.Name == "Thing" && n.Package == "a"), Is.EqualTo(1));
        Assert.That(qualified.Ir!.Names.Values.Count(n => n.Name == "Thing" && n.Package == "b"), Is.EqualTo(1));
    }

    [Test]
    public void AStringsDerivedLengthIsRenamedWithIt()
    {
        const string root = "module r.main;\nstring Greeting = \"hi\";\nsystem s once { uint n = GreetingLength; }\n";
        CompileResult result = SpineCompiler.CompileFrontEnd([("r/main.xs", root)], packages: [new("r", [], "r/package.xsp")]);
        Assert.That(result.Success, Is.True, string.Join("\n", result.Problems));
        string emitted = result.Ir!.Names.Single(pair => pair.Value.Name == "Greeting").Key;
        Assert.That(result.Ir.Helpers.Single(h => h.Text.Contains(emitted + "[")).Text, Does.Contain(emitted + "Length"));
        Assert.That(result.Ir.Doll1Systems.Single().BodyText, Does.Contain(emitted + "Length"));
    }

    [Test]
    public void SameNamedInternalsInTwoPackagesCompileTogether()
    {
        const string a = "module a.m;\ncomponent Spark { float x; }\nsystem a_tick each entity e (inout Spark s) { s.x = 1.0; }\n";
        const string b = "module b.n;\ncomponent Spark { float y; }\nsystem b_tick each entity e (inout Spark s) { s.y = 2.0; }\n";
        const string root = "module r.main;\nuse a.m;\nuse b.n;\n";
        CompileResult result = Front(("a/m.xs", a), ("b/n.xs", b), ("r/main.xs", root));
        Assert.That(result.Success, Is.True, string.Join("\n", result.Problems));
        SpineIr ir = result.Ir!;
        Assert.That(ir.Components.Count(c => c.Name.StartsWith("_xsp_") && c.Name.EndsWith("__Spark")), Is.EqualTo(2));
        Assert.That(ir.Components.Select(c => c.Name).Distinct().Count(), Is.EqualTo(ir.Components.Count));
        Assert.That(ir.Names.Values.Count(n => n.Name == "Spark"), Is.EqualTo(2));
        Assert.That(ir.Doll1Systems.Select(s => s.Name).Distinct().Count(), Is.EqualTo(ir.Doll1Systems.Count));
    }
}
