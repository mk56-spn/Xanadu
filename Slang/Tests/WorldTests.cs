using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>The GPU world (xanadu.world, <see cref="BuildWorld"/>): components and tags as shared columns, systems as passes, groups as the schedule's head.</summary>
[TestFixture]
public sealed class WorldTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private const string Head = """
        import xanadu;
        [Component] struct Spot { float2 at; };
        [Component] struct Speed { float2 by; };
        [Tag] struct Hot {};

        """;

    private static string Lowered(string body) => BuildWorld.Lower(Head + body);

    private static string Schedule(string lowered)
    {
        int open = lowered.IndexOf("void graph()", System.StringComparison.Ordinal);
        return lowered[open..lowered.IndexOf('\n', open)];
    }

    [Test]
    public void FountainCompilesOnTheWorld()
    {
        string folder = Path.Combine(Path.GetDirectoryName(ShippedLibrary.Path)!, "Lab/fountain");
        CompiledShader compiled = SlangShaders.CompileEffectBody("fountain", ShaderStack.Compose(folder, ShaderStack.Read(folder)));
        StackBuild build = compiled.Build!.Shape;

        Assert.That(build.Buffers.Single(b => b.Name == BuildWorld.Column("Particle", "fountain")).Shared, Is.True);
        Assert.That(build.Buffers.Single(b => b.Name == "world_generations").Shared, Is.True);
        Assert.That(build.Buffers.Single(b => b.Name == BuildWorld.Stamps("Fountain", "fountain")).Shared, Is.True);
        Assert.That(build.Buffers.Single(b => b.Name == "shown_items").Shared, Is.False, "the draw's list is the stack's own");
    }

    [Test]
    public void ParticlesCompileOnTheWorld()
    {
        string folder = Path.Combine(Path.GetDirectoryName(ShippedLibrary.Path)!, "Lab/particles");
        StackBuild build = SlangShaders.CompileEffectBody("particles", ShaderStack.Compose(folder, ShaderStack.Read(folder))).Build!.Shape;

        Assert.That(build.Buffers.Where(b => b.Shared).Select(b => b.Name),
            Does.Contain(BuildWorld.Column("Particle", "particles")).And.Contain(BuildWorld.Column("Trail", "particles")).And.Contain(BuildWorld.Column("Death", "particles")));
    }

    [Test]
    public void SystemsRunInGroupsThenFlush()
    {
        string lowered = Lowered("""
            [System(Input)] void steer(inout Speed s) { }
            void graph() { }
            [System] void move(Speed s, inout Spot p) { }
            """);

        string end = BuildQueries.GroupEnd(true);
        Assert.That(Schedule(lowered), Does.Contain($"steer(); {end}move(); {end}"));
        Assert.That(lowered, Does.Contain("void moveSystem(Speed s, inout Spot p)"));
        Assert.That(lowered, Does.Contain("[Pass(over: moveQuery)]\nvoid move(uint k)"));
        Assert.That(lowered, Does.Contain($"if ({BuildWorld.Stamps("Speed")}[index] == entity.generation && {BuildWorld.Stamps("Spot")}[index] == entity.generation) moveQuery.add(entity);"));
    }

    [Test]
    public void AWriterRunsBeforeItsReaders()
    {
        string lowered = Lowered("""
            [System] void move(Speed s, inout Spot p) { }
            [System] void steer(out Speed s) { }
            void graph() { }
            """);

        Assert.That(Schedule(lowered), Does.Contain("steer(); move();"));
    }

    [Test]
    public void TwoUnorderedWritersAreAProblem()
    {
        var problem = Assert.Throws<BuildProblem>(() => Lowered("""
            [System] void a(out Spot p) { }
            [System] void b(out Spot p) { }
            void graph() { }
            """));

        Assert.That(problem!.Message, Does.Contain("Spot"));
    }

    [Test]
    public void TagsFilterAndThreadSystemsStayPasses()
    {
        string lowered = Lowered("""
            [System(Sim, 1, over: 1)] void plan(uint i) { }
            [System] [With(Hot)] [Without(Speed)] void glow(Entity e, Spot p) { }
            void graph() { }
            """);

        Assert.That(lowered, Does.Contain("[Pass(1, over: 1)]"));
        Assert.That(lowered, Does.Contain($"if ({BuildWorld.Stamps("Spot")}[index] == entity.generation && {BuildWorld.Stamps("Hot")}[index] == entity.generation && {BuildWorld.Stamps("Speed")}[index] != entity.generation) glowQuery.add(entity);"));
        Assert.That(Schedule(lowered), Does.Contain("plan(); glow();"));
    }

    [Test]
    public void AGroupGraphCallsRunsThere()
    {
        string lowered = Lowered("""
            [Group] struct Late {};
            [System] void move(Speed s, inout Spot p) { }
            [System(Late)] void glow(Spot p) { }
            [Pass(over: 4)] void build(uint i) { }
            void graph() { build(); Late(); }
            """);

        Assert.That(Schedule(lowered), Does.Contain($"move(); {BuildQueries.GroupEnd(true)} build(); glow(); world.flush();"));
    }

    [Test]
    public void ASystemNamesComponents()
    {
        var problem = Assert.Throws<BuildProblem>(() => Lowered("""
            [System] void a(inout float2 p) { }
            void graph() { }
            """));

        Assert.That(problem!.Message, Does.Contain("no component"));
    }

    [Test]
    public void AQueryIsFilledAfterEachFlush()
    {
        string lowered = Lowered("""
            [With(Hot)] [Without(Speed)] Query<Spot> warm;
            [System] void move(inout Spot p) { }
            void graph() { }
            """);

        Assert.That(lowered, Does.Contain("Gathered<Entity> warm;"));
        Assert.That(Schedule(lowered), Does.Contain("move(); " + BuildQueries.GroupEnd(true)));
        Assert.That(lowered, Does.Contain($"if ({BuildWorld.Stamps("Spot")}[index] == entity.generation && {BuildWorld.Stamps("Hot")}[index] == entity.generation && {BuildWorld.Stamps("Speed")}[index] != entity.generation) warm.add(entity);"));
    }

    [Test]
    public void SystemsAskingTheSameShareAList()
    {
        string lowered = Lowered("""
            Query<Spot> spots;
            [System] void move(inout Spot p) { }
            [System(Geometry)] void glow(Entity e, Spot p) { }
            [System(Geometry)] [With(Hot)] void heat(Spot p) { }
            void graph() { }
            """);

        Assert.That(lowered, Does.Contain("[Pass(over: spots)]\nvoid move(uint k)"));
        Assert.That(lowered, Does.Contain("[Pass(over: spots)]\nvoid glow(uint k)"));
        Assert.That(lowered, Does.Contain("[Pass(over: heatQuery)]\nvoid heat(uint k)"));
        Assert.That(lowered, Does.Not.Contain("moveQuery"));
    }

    [Test]
    public void ThreadSystemsAloneFlushThroughTheLibrary()
    {
        string lowered = Lowered("""
            [System(Sim, 1, over: 1)] void plan(uint i) { }
            void graph() { }
            """);

        Assert.That(Schedule(lowered), Does.Contain("plan(); " + BuildQueries.GroupEnd(false)));
        Assert.That(lowered, Does.Not.Contain("queriesGathered"));
    }

    [Test]
    public void AQueryWithoutSystemsIsFilledFirstThing()
    {
        string lowered = Lowered("""
            Query<Spot> spots;
            void graph() { }
            """);

        Assert.That(Schedule(lowered), Does.Contain("{ " + BuildQueries.Refresh));
    }

    [Test]
    public void AQueryNamesComponents()
    {
        var problem = Assert.Throws<BuildProblem>(() => Lowered("""
            Query<float2> spots;
            void graph() { }
            """));

        Assert.That(problem!.Message, Does.Contain("no component"));
    }

    [Test]
    public void ASystemIsUsedThoughNothingNamesIt()
    {
        string[] lines = """
            [Component] struct Spot { float2 at; };
            [System(Sim)] [With(Spot)]
            void drift(inout Spot s) { s.at += 1; }
            void stray() { }
            """.Split('\n');
        var faded = SlangUnused.Find(lines).ToDictionary(f => lines[f.Line].Substring(f.Column, f.Length), f => f.Reason);

        Assert.That(faded.ContainsKey("drift"), Is.False);
        Assert.That(faded["stray"], Is.EqualTo(SlangUnused.NeverUsed));
    }
}
