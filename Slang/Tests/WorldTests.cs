using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>The GPU world (xanadu.world, <see cref="BuildWorld"/>): an archetype store of a few shared lists, components and tags as numbered kinds, systems as passes over its rows, groups as the schedule's head.</summary>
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

        Assert.That(build.Buffers.Single(b => b.Name == "world_generations").Shared, Is.True);
        Assert.That(build.Buffers.Single(b => b.Name == "world_heapA").Shared, Is.True);
        Assert.That(build.Buffers.Single(b => b.Name == "shown_items").Shared, Is.False, "the draw's list is the stack's own");
    }

    [Test]
    public void TheWorldIsTheSameListsWhateverItsKinds()
    {
        string folder = Path.Combine(Path.GetDirectoryName(ShippedLibrary.Path)!, "Lab/particles");
        StackBuild build = SlangShaders.CompileEffectBody("particles", ShaderStack.Compose(folder, ShaderStack.Read(folder))).Build!.Shape;
        string fountain = Path.Combine(Path.GetDirectoryName(ShippedLibrary.Path)!, "Lab/fountain");
        StackBuild other = SlangShaders.CompileEffectBody("fountain", ShaderStack.Compose(fountain, ShaderStack.Read(fountain))).Build!.Shape;

        Assert.That(build.Buffers.Where(b => b.Shared).Select(b => b.Name), Is.EquivalentTo(other.Buffers.Where(b => b.Shared).Select(b => b.Name)));
        Assert.That(build.Buffers.Count(b => b.Name.StartsWith("world_")), Is.LessThan(20));
    }

    [Test]
    public void KindsAreNumberedByStackAndName()
    {
        Assert.That(BuildWorld.Id("Particle", "Lab/fountain"), Is.EqualTo(BuildWorld.Id("Particle", "Lab/fountain")));
        Assert.That(BuildWorld.Id("Particle", "Lab/fountain"), Is.Not.EqualTo(BuildWorld.Id("Particle", "Lab/particles")));
        Assert.That(BuildWorld.Lower(Head + "void graph() { }"), Does.Contain($"extension Spot : IComponent {{ static uint id() {{ return {BuildWorld.Id("Spot")}u; }} }}"));
    }

    [Test]
    public void SparksBuildTheirTreeInCollide()
    {
        string folder = Path.Combine(Path.GetDirectoryName(ShippedLibrary.Path)!, "Lab/bvh_sparks");
        CompiledShader compiled = SlangShaders.CompileEffectBody("Lab/bvh_sparks", ShaderStack.Compose(folder, ShaderStack.Read(folder)));

        Assert.That(compiled.Groups.Select(g => g.Name), Is.EqualTo(new[] { "Sim", "Collide" }));
        Assert.That(compiled.Groups[1].Passes, Does.Contain("code").And.Contain("move"));
        Assert.That(compiled.Build!.Passes.Select(p => p.Name), Does.Contain("world.flush"));
    }

    [Test]
    public void SystemsRunInGroupsThenFlush()
    {
        string lowered = Lowered("""
            [System(Input)] void steer(inout Speed s) { }
            void graph() { }
            [System] void move(Speed s, inout Spot p) { }
            """);

        string end = BuildQueries.GroupEnd(false);
        Assert.That(Schedule(lowered), Does.Contain($"steer(); {end}move(); {end}"));
        Assert.That(lowered, Does.Contain("void moveSystem(Speed s, inout Spot p)"));
        Assert.That(lowered, Does.Contain("[Pass(over: world)]\nvoid move(uint k)"));
        Assert.That(lowered, Does.Contain("if (!(world.holds(row.y, Speed.id()) && world.holds(row.y, Spot.id()))) return;"));
        Assert.That(lowered, Does.Contain("pColumn[local] = p;"));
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
        Assert.That(lowered, Does.Contain("if (!(world.holds(row.y, Spot.id()) && world.holds(row.y, Hot.id()) && !world.holds(row.y, Speed.id()))) return;"));
        Assert.That(Schedule(lowered), Does.Contain("plan(); glow();"));
    }

    [Test]
    public void AGroupGoesWhereItSays()
    {
        string source = Head + """
            [Group(after: Input)] struct Early {};
            [Group] struct Late {};
            [Group(before: Sim)] struct Plan {};
            [System] void move(Speed s, inout Spot p) { }
            [System(Late)] void glow(Spot p) { }
            [System(Plan)] void think(Spot p) { }
            [System(Early)] void steer(inout Speed s) { }
            void graph() { }
            """;
        string lowered = BuildWorld.Lower("Lab/test", source, out GraphGroup[] groups);
        string end = BuildQueries.GroupEnd(false);

        Assert.That(Schedule(lowered), Does.Contain($"steer(); {end}think(); {end}move(); {end}glow(); {end}"));
        Assert.That(groups.Select(g => (g.Name, g.Own, g.Gap)), Is.EqualTo(new[] { ("Early", true, 1), ("Plan", true, 1), ("Sim", false, 2), ("Late", true, 6) }));
    }

    [Test]
    public void GraphRunsNoGroup()
    {
        var problem = Assert.Throws<BuildProblem>(() => Lowered("""
            [Group] struct Late {};
            [System(Late)] void glow(Spot p) { }
            void graph() { Late(); }
            """));

        Assert.That(problem!.Message, Does.Contain("[Group(after: Sim)]"));
    }

    [Test]
    public void AScheduleSystemRunsItsCallsInItsGroup()
    {
        string lowered = Lowered("""
            [Group(after: Sim)] struct Collide {};
            [Pass(over: 4)] void build(uint i) { }
            [System(Collide)]
            void grow()
            {
                build();
            }
            [System(Collide)] void move(inout Spot p) { }
            void graph() { }
            """);

        Assert.That(Schedule(lowered), Does.Contain($"{{ build(); move(); {BuildQueries.GroupEnd(false)}"));
        Assert.That(lowered, Does.Not.Contain("void grow"));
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
        Assert.That(lowered, Does.Contain("if (world.holds(row.y, Spot.id()) && world.holds(row.y, Hot.id()) && !world.holds(row.y, Speed.id())) warm.add(entity);"));
    }

    [Test]
    public void SystemsNeedNoListsOfTheirOwn()
    {
        string lowered = Lowered("""
            [System] void move(inout Spot p) { }
            [System(Geometry)] [With(Hot)] void heat(Spot p) { }
            void graph() { }
            """);

        Assert.That(lowered, Does.Not.Contain("Gathered<Entity>"));
        Assert.That(lowered, Does.Not.Contain("queriesGathered"));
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
