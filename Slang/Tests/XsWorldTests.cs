using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>An XSlang stack's world through the compile (Docs/xslang/migration.md §8, batch D): groups, the flush, queries.</summary>
[TestFixture]
public sealed class XsWorldTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("xs", ShaderStack.Compose("xs", [new StackFile("graph.xs", source)]));

    /// <summary>bear reads what plan writes; move runs on what bear adds once Sim has flushed; speck draws the query after.</summary>
    private const string Sparks = """
        import xanadu;

        const uint COUNT = 64;

        component Spark
        {
            float2 position;
            float age;
        }

        tag Old;

        resource Births births;
        query living = entity with Spark max COUNT;

        system move in Sim each entity e (inout Spark s) without Old
        {
            s.age += dt;
            if (s.age > 1)
                add Old to e;
            if (s.age > 2)
                despawn e;
        }

        system bear in Sim each i < births.due max COUNT reads births
        {
            Entity e = spawn;
            Spark s;
            s.position = float2(i, 0);
            s.age = 0;
            add s to e;
        }

        system plan in Sim once writes births
        {
            births.step(COUNT, COUNT);
        }

        system speck each entity e (in Spark s) in living
        {
            ItemVertex corner(uint k)
            {
                ItemVertex v = item.corner(k);
                v.position = v.rest.position + s.position;
                return v;
            }
            raster 4 corners of corner as strip
            each fragment ItemInput f
            {
                merge float4(1, 1, 1, 1) into frame;
            }
        }
        """;

    [Test]
    public void SimRunsItsSystemsThenTheFlushThenTheQueriesThenTheDraw()
    {
        CompiledShader compiled = Compile(Sparks);
        StackBuild plan = compiled.Build!.Shape;
        string[] run = [.. plan.Schedule.Select(step => step switch
        {
            BuildCall call => plan.Passes[call.Pass].Called,
            BuildDraw draw => plan.Passes[draw.Pass].Called,
            _ => "?",
        })];
        string[] expected = ["move", "plan", "bear", .. BuildQueries.FlushPasses, BuildQueries.Cleared, BuildQueries.Gathered, "speck"];
        Assert.That(run, Is.EqualTo(expected));
        Assert.That(compiled.Groups.Select(group => (group.Name, string.Join(" ", group.Passes))), Is.EqualTo(new[] { ("Sim", "move plan bear") }));
    }

    [Test]
    public void TheWorldAndTheQueryAreBlocksTheirPassesRunOver()
    {
        StackBuild plan = Compile(Sparks).Build!.Shape;
        Assert.That(plan.Bundles.Select(bundle => bundle.Name), Is.EqualTo(new[] { "world", "living" }));
        Assert.That(plan.Buffers.Single(buffer => buffer.Name == "living_items").Count, Is.EqualTo(64));
        BuildPass move = plan.Passes.Single(pass => pass.Name == "move");
        Assert.That(plan.Buffers[move.OverBuffer].Bundle, Is.EqualTo("world"));
        BuildPass speck = plan.Passes.Single(pass => pass.Name == "speck");
        Assert.That(plan.Buffers[speck.CopiesBuffer].Bundle, Is.EqualTo("living"));
    }

    [Test]
    public void ASystemOverEntitiesSaysItsGroup()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile(Sparks.Replace("system move in Sim each", "system move each")));
        Assert.That(problem!.Message, Does.Contain("move runs over the world's entities, so it says its group"));
    }

    [Test]
    public void AGroupTheWorldDoesntHaveIsRefused()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile(Sparks.Replace("system plan in Sim", "system plan in Physics")));
        Assert.That(problem!.Message, Does.Contain("plan runs in Physics, which is no group"));
    }
}
