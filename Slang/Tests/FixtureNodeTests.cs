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

    private static string Timeline()
    {
        string folder = Path.Combine(Path.GetDirectoryName(ShippedLibrary.Path)!, "Engine/timeline");
        return ShaderStack.Compose("Engine/timeline", ShaderStack.Read(folder));
    }

    [Test]
    public void TheTimelineDeclaresItsFixture()
    {
        StackFixture fixture = FixtureNodes.Of(Timeline()).Single();
        Assert.That(fixture.Name, Is.EqualTo("forty"));
        Assert.That(fixture.Sizes.Select(s => s.List), Is.EqualTo(new[] { "marks", "curves", "points", "pickables" }));
    }

    [Test]
    public void UnaskedTheFixtureIsNeverCompiled()
    {
        CompiledShader compiled = SlangShaders.CompileEffectBody("timeline", Timeline());
        StackBuild build = compiled.Build!.Shape;
        Assert.That(build.Passes.Select(p => p.Name), Has.None.EqualTo("layMarks"));
        Assert.That(build.Buffers.Single(b => b.Name == "marks").Host, Is.True);
    }

    [Test]
    public void AskedTheFixtureStandsInForTheHost()
    {
        CompiledShader compiled = SlangShaders.CompileEffectBody("timeline", FixtureNodes.Ask(Timeline(), "forty"));
        StackBuild build = compiled.Build!.Shape;
        BuildBuffer marks = build.Buffers.Single(b => b.Name == "marks");
        Assert.That((marks.Host, marks.Cached, marks.Count), Is.EqualTo((false, true, 40L)));
        Assert.That(build.Buffers.Single(b => b.Name == "curves").Count, Is.EqualTo(4 * 49));
        Assert.That(build.Passes.Select(p => p.Name), Does.Contain("layMarks").And.Contain("layPickables"));
        Assert.That(compiled.Params.Single(p => p.Name == "markCount").Default.X, Is.EqualTo(40));
        Assert.That(compiled.Params.Single(p => p.Name == "axis").Default.Y, Is.EqualTo(4000));
    }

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
        string source = FixtureNodes.Ask(Timeline(), "forty");
        Assert.That(FixtureNodes.Lower(source).Count(c => c == '\n'), Is.EqualTo(source.Count(c => c == '\n')));
        Assert.That(FixtureNodes.Lower(Timeline()).Count(c => c == '\n'), Is.EqualTo(Timeline().Count(c => c == '\n')));
    }
}
