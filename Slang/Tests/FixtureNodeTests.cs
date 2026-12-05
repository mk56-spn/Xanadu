using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Fixtures: asked, a hosted stack runs from its fixture with no host; unasked, the fixture files are gone.</summary>
[TestFixture]
public sealed class FixtureNodeTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private const string Hosted = """
        import xanadu;
        [Host] List<float> given;
        List<float> made;
        [Default(0)] uniform uint count;
        [Pass(over: count)]
        void double(uint i) { made[i] = given[i] * 2; }
        void graph() { double(); }
        """;

    private const string Fixture = """
        [Pass(over: 8)]
        void fill(uint i) { given[i] = float(i); }
        [Fixture(given: 8, made: 8)]
        void eight() { count = 8; fill(); }
        """;

    private static string HostedStack(string fixture) =>
        ShaderStack.Compose("hosted", [new StackFile("graph.slang", Hosted), new StackFile("fixture.slang", fixture)]);

    [Test]
    public void AFixtureSizesListsTheGpuWrites()
    {
        StackBuild build = SlangShaders.CompileEffectBody("hosted", FixtureNodes.Ask(HostedStack(Fixture), "eight")).Build!.Shape;
        Assert.That(build.Buffers.Single(b => b.Name == "made").Count, Is.EqualTo(8));
        Assert.That(build.Passes.Select(p => p.Name), Is.EqualTo(new[] { "fill", "double" }));
    }

    [Test]
    public void SizingAListTheStackHasNotIsAProblem() =>
        Assert.Throws<BuildProblem>(() => FixtureNodes.Lower(FixtureNodes.Ask(HostedStack(Fixture.Replace("made: 8", "maed: 8")), "eight")));

    [Test]
    public void TheCanvasRunsFromItsTreeWithItsDrawsSaid()
    {
        string folder = Path.Combine(Path.GetDirectoryName(ShippedLibrary.Path)!, "Engine/canvas");
        string source = FixtureNodes.Ask(ShaderStack.Compose("Engine/canvas", ShaderStack.Read(folder)), "smallTree");
        CompiledShader compiled = SlangShaders.CompileEffectBody("canvas", source);
        StackBuild build = compiled.Build!.Shape;
        Assert.That(build.Buffers.Where(b => b.Host), Is.Empty);
        Assert.That(build.Buffers.Single(b => b.Name == "placed").Count, Is.EqualTo(9));
        Assert.That(compiled.Params.Single(p => p.Name == "rowCount").Default.X, Is.EqualTo(8));
        Assert.That(FixtureNodes.Lower(source), Does.Contain("ItemVertex xanaduFixtured_ordered(").And.Contain("copies: 9"));
    }

    [Test]
    public void LinesStayPut()
    {
        string source = FixtureNodes.Ask(HostedStack(Fixture), "eight");
        Assert.That(FixtureNodes.Lower(source).Count(c => c == '\n'), Is.EqualTo(source.Count(c => c == '\n')));
        Assert.That(FixtureNodes.Lower(HostedStack(Fixture)).Count(c => c == '\n'), Is.EqualTo(HostedStack(Fixture).Count(c => c == '\n')));
    }
}
