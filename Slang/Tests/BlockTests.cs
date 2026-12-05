using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Blocks: a library struct that owns its lists and passes, used by declaring it (<c>block Field field[w, h];</c>).</summary>
[TestFixture]
public sealed class BlockTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("block", ShaderStack.Compose("block", [new StackFile("graph.xs", source)]));

    private const string Graph = """
        import xanadu;

        [Default(2)] uniform float fade;
        block Field field[64, 32];
        block Field small[8, 8];

        system stir after field_spread each i < 64 writes field
        {
            field.deposit(float2(i / 64.0, 0.5), 0.25 * field.at(float2(0.5, 0.5)));
        }

        field.spread(fade, 0.4);
        small.spread(1, 0.5);
        """;

    [Test]
    public void ADeclaredBlockLaysOutItsListsUnderItsName()
    {
        StackBuild build = Compile(Graph).Build!.Shape;
        List<BuildBuffer> buffers = [.. build.Buffers];

        Assert.That(buffers.Select(buffer => buffer.Name), Is.SupersetOf(new[] { "field_cells", "field_before", "field_deposits", "small_cells" }));
        Assert.That(buffers.Single(buffer => buffer.Name == "field_cells").Count, Is.EqualTo(64 * 32));
        Assert.That(buffers.Single(buffer => buffer.Name == "small_deposits").Count, Is.EqualTo(64));
        Assert.That(buffers.Single(buffer => buffer.Name == "field_before").Source, Is.EqualTo(buffers.FindIndex(buffer => buffer.Name == "field_cells")));
    }

    [Test]
    public void ABlocksPassRunsOverItsOwnSizeOncePerDeclaration()
    {
        StackBuild build = Compile(Graph).Build!.Shape;
        var runs = new List<StackBuild.Run>();
        build.Walk(name => name == "fade" ? new BuildValue(2, false) : null, runs);
        string[] called = [.. runs.Select(run => build.Passes[run.Pass].Called)];

        Assert.That(called, Is.EquivalentTo(new[] { "stir", "field.spread", "small.spread" }));
        Assert.That(System.Array.IndexOf(called, "field.spread"), Is.LessThan(System.Array.IndexOf(called, "stir")));
        Assert.That(runs.Single(run => build.Passes[run.Pass].Called == "field.spread").Over, Is.EqualTo(64u * 32));
        Assert.That(runs.Single(run => build.Passes[run.Pass].Called == "small.spread").Over, Is.EqualTo(64u));
    }

    [Test]
    public void FloatArgumentsGoAsTheirBits()
    {
        StackBuild build = Compile(Graph).Build!.Shape;
        var runs = new List<StackBuild.Run>();
        build.Walk(name => name == "fade" ? new BuildValue(2, false) : null, runs);
        StackBuild.Run spread = runs.Single(run => build.Passes[run.Pass].Called == "field.spread");

        Assert.That(System.BitConverter.UInt32BitsToSingle(spread.Values[0]), Is.EqualTo(2f));
        Assert.That(System.BitConverter.UInt32BitsToSingle(spread.Values[1]), Is.EqualTo(0.4f));
    }

    [Test]
    public void APassTheBlockDoesntHaveIsNamed()
    {
        string wrong = Graph.Replace("field.spread(fade, 0.4);", "field.blur(fade);").Replace("after field_spread ", "");
        Assert.That(() => Compile(wrong), Throws.Exception.With.Message.Contains("blur"));
    }

    [Test]
    public void ABlockIsSizedAsItSays()
    {
        string wrong = Graph.Replace("block Field field[64, 32];", "block Field field[64];");
        Assert.That(() => Compile(wrong), Throws.Exception.With.Message.Contains("a Field is sized by w, h"));
    }

    private const string Generic = """
        import xanadu;

        struct Hit { float2 at; uint by; uint pad; };

        block Gathered<Hit> hits[128];

        system plan once writes hits { hits.clear(); }

        system hit after plan each i < 128 writes hits
        {
            Hit h = { float2(i, 0), i, 0 };
            hits.add(h);
        }
        """;

    [Test]
    public void AGenericBlockHoldsTheDeclaredType()
    {
        StackBuild build = Compile(Generic).Build!.Shape;
        List<BuildBuffer> buffers = [.. build.Buffers];

        Assert.That(buffers.Single(buffer => buffer.Name == "hits_items").Type, Is.EqualTo("Hit"));
        Assert.That(buffers.Single(buffer => buffer.Name == "hits_tally").Stored, Is.True);
        Assert.That(build.Bundles.Single().Type, Is.EqualTo("Gathered<Hit>"));
    }

    [Test]
    public void AGenericBlockSaysWhatItHolds()
    {
        Assert.That(() => Compile(Generic.Replace("Gathered<Hit> hits", "Gathered hits")), Throws.Exception.With.Message.Contains("say what hits holds"));
    }

    private const string Placed = """
        import xanadu;

        block World w[256];
        block Slots spare[32];

        system step each i < 256 writes w, spare
        {
            Entity e = w.spawn();
            uint slot;
            if (spare.take(slot))
                w.despawn(e);
        }
        """;

    [Test]
    public void ABlockInABlockLaysItsListsByTheirPath()
    {
        StackBuild build = Compile(Placed).Build!.Shape;
        List<BuildBuffer> buffers = [.. build.Buffers];

        Assert.That(buffers.Select(buffer => buffer.Name), Is.EqualTo(new[]
            { "w_generations", "w_places_given", "w_places_tally", "w_homes", "w_rows", "w_archetypes", "w_hashes", "w_fills", "w_heapA", "w_heapB",
              "w_heads", "w_moving", "w_commands", "w_payload", "w_tally", "w_live", "spare_given", "spare_tally" }));
        Assert.That(buffers.Single(buffer => buffer.Name == "w_commands").Type, Is.EqualTo("WorldCommand"));
        Assert.That(buffers.Single(buffer => buffer.Name == "w_places_given"), Has.Property("Type").EqualTo("uint").And.Property("Count").EqualTo(256));
        Assert.That(buffers.Single(buffer => buffer.Name == "spare_given").Count, Is.EqualTo(32));
        Assert.That(buffers.Where(buffer => buffer.Name.StartsWith("w_", System.StringComparison.Ordinal)).All(buffer => buffer.Bundle == "w"), Is.True);
    }

    private const string Meshed = """
        import xanadu;

        [Cached] block Meshes pool[4];

        system make each i < 4 * 128 in groups of 128 writes pool { pool.grid(Sphere(100), pool.page(i, 1), uint2(8)); }

        system shown launch grid(4, 1) cell page each meshlet m (128 corners, 128 triangles) counts pool.counts() reads pool
        {
            m = pool.pulled(m, Placement3(), Camera(900));
            raster m

            each fragment ItemInput f
            {
                merge float4(1) into frame;
            }
        }
        """;

    [Test]
    public void ACachedBlocksListsAreCached()
    {
        List<BuildBuffer> buffers = [.. Compile(Meshed).Build!.Shape.Buffers.Where(buffer => buffer.Bundle == "pool")];

        Assert.That(buffers.Select(buffer => buffer.Name), Is.EqualTo(new[] { "pool_corners", "pool_triangles", "pool_pages", "pool_book" }));
        Assert.That(buffers.All(buffer => buffer.Cached), Is.True);
        Assert.That(buffers.Single(buffer => buffer.Name == "pool_corners").Count, Is.EqualTo(4 * 128));
        Assert.That(buffers.Single(buffer => buffer.Name == "pool_book").Count, Is.EqualTo(5));
    }

    [Test]
    public void ABlockThatChangesEveryFrameIsNeverCached()
    {
        Assert.That(() => Compile(Graph.Replace("block Field small[8, 8];", "[Cached] block Field small[8, 8];")),
            Throws.Exception.With.Message.Contains("never [Cached]"));
    }
}
