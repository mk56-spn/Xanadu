using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>XSlang's <c>block T name[n]</c> (a library's storage) and a meshlet's own <c>counts</c>, through the compile.</summary>
[TestFixture]
public sealed class XsBlockTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static StackBuild Plan(string source) =>
        SlangShaders.CompileEffectBody("xs", ShaderStack.Compose("xs", [new StackFile("graph.xs", source)])).Build!.Shape;

    private const string Pooled = """
        import xanadu;

        const uint PAGES = 4;
        LIFE block Meshes pool[PAGES];

        system make each i < PAGES * 128 in groups of 128 writes pool
        {
            pool.grid(Sphere(100), i, uint2(16, 16), 0, 0);
        }

        system shown launch grid(PAGES, 1) cell page each meshlet m (128 corners, 128 triangles) counts pool.counts() reads pool
        {
            m = pool.pulled(m, Placement3(), Camera(10, 700));
            raster m

            each fragment ItemInput f
            {
                merge float4(f.uv, 0, 1) into frame;
            }
        }
        """;

    [Test]
    public void ABlockLaysItsLibraryLists()
    {
        StackBuild plan = Plan(Pooled.Replace("LIFE ", "[Cached] "));
        Assert.That(plan.Bundles.Select(bundle => bundle.Name), Does.Contain("pool"));
        BuildBuffer[] lists = [.. plan.Buffers.Where(buffer => buffer.Bundle == "pool")];
        Assert.That(lists, Is.Not.Empty);
        Assert.That(lists.All(list => list.Cached));
    }

    [Test]
    public void AMeshletCountsItsOwnCopy()
    {
        StackBuild plan = Plan(Pooled.Replace("LIFE ", ""));
        BuildPass shown = plan.Passes.Single(pass => pass.Name == "shown");
        Assert.That(shown.Mesh!.Value.Counts, Is.EqualTo("shown_made"));
    }

    [Test]
    public void ABlockTakesItsTypesSizes() =>
        Assert.That(() => Plan(Pooled.Replace("LIFE ", "").Replace("pool[PAGES]", "pool")),
            Throws.InvalidOperationException.With.Message.Contains("a Meshes is sized by most"));

    [Test]
    public void AnUnknownBlockIsRefused() =>
        Assert.That(() => Plan(Pooled.Replace("block Meshes", "block Mashes").Replace("LIFE ", "")),
            Throws.InvalidOperationException.With.Message.Contains("Mashes isn't a block a library ships"));

    private const string Spread = """
        import xanadu;

        block Field field[64, 32];
        [Default(1)] uniform float fade;
        [Default(0.4)] uniform float amount;

        system pour each i < 64 * 32 writes field
        {
            field.deposit(float2(i % 64, i / 64) / float2(64, 32), 0.1);
        }

        field.spread(fade, amount) when fade > 0;

        float4 shade(ItemInput i) { return float4(field.shown(i.uv), 0, 0, 1); }
        """;

    [Test]
    public void ABlocksPassRunsAtTheTopLevel()
    {
        StackBuild plan = Plan(Spread.Replace("system pour each", "system pour after field_spread each"));
        BuildBranch branch = plan.Schedule.OfType<BuildBranch>().Single();
        BuildCall spread = (BuildCall)branch.Yes.Single();
        Assert.That(plan.Passes[spread.Pass].Name, Is.EqualTo("spread"));
        Assert.That(spread.Arguments, Has.Length.EqualTo(2));
    }

    [Test]
    public void ABlocksPassIsOrderedByWhatItWrites() =>
        Assert.That(() => Plan(Spread), Throws.InvalidOperationException.With.Message.Contains("both write field"));
}
