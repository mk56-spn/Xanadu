using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Blocks: a library struct that owns its lists and passes, used by declaring it (<c>[Size(w, h)] Field field;</c>).</summary>
[TestFixture]
public sealed class BlockTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("block", ShaderStack.Compose("block", [new StackFile("graph.slang", source)]));

    private const string Graph = """
        import xanadu;

        [Default(2)] uniform float fade;
        [Size(64, 32)] Field field;
        [Size(8, 8)] Field small;

        [Pass(64, over: 64)]
        void stir(uint i, float amount)
        {
            field.deposit(float2(i / 64.0, 0.5), amount * field.at(float2(0.5, 0.5)));
        }

        void graph()
        {
            stir(0.25);
            field.spread(fade, 0.4);
            small.spread(1, 0.5);
        }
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

        Assert.That(runs.Select(run => build.Passes[run.Pass].Called), Is.EqualTo(new[] { "stir", "field.spread", "small.spread" }));
        Assert.That(runs[1].Over, Is.EqualTo(64u * 32));
        Assert.That(runs[2].Over, Is.EqualTo(64u));
    }

    [Test]
    public void FloatArgumentsGoAsTheirBits()
    {
        StackBuild build = Compile(Graph).Build!.Shape;
        var runs = new List<StackBuild.Run>();
        build.Walk(name => name == "fade" ? new BuildValue(2, false) : null, runs);

        Assert.That(System.BitConverter.UInt32BitsToSingle(runs[0].Values[0]), Is.EqualTo(0.25f));
        Assert.That(System.BitConverter.UInt32BitsToSingle(runs[1].Values[0]), Is.EqualTo(2f));
        Assert.That(System.BitConverter.UInt32BitsToSingle(runs[1].Values[1]), Is.EqualTo(0.4f));
    }

    [Test]
    public void APassTheBlockDoesntHaveIsNamed()
    {
        string wrong = Graph.Replace("field.spread(fade, 0.4);", "field.blur(fade);");
        Assert.That(() => Compile(wrong), Throws.Exception.With.Message.Contains("no pass blur").And.Message.Contains("spread"));
    }

    [Test]
    public void ABlockIsSizedAsItSays()
    {
        string wrong = Graph.Replace("[Size(64, 32)] Field field;", "[Size(64)] Field field;");
        Assert.That(() => Compile(wrong), Throws.Exception.With.Message.Contains("sized by w and h"));
    }

    private const string Generic = """
        import xanadu;

        struct Hit { float2 at; uint by; uint pad; };

        [Size(128)] Events<Hit> hits;

        [Pass(1, over: 1)]
        void plan(uint i) { hits.turn(); }

        [Pass(64, over: 128)]
        void hit(uint i)
        {
            if (i < hits.heard && hits[i].by == 0)
                return;
            Hit h = { float2(i, 0), i, 0 };
            hits.add(h);
        }

        void graph() { plan(); hit(); }
        """;

    [Test]
    public void AGenericBlockHoldsTheDeclaredType()
    {
        StackBuild build = Compile(Generic).Build!.Shape;
        List<BuildBuffer> buffers = [.. build.Buffers];

        Assert.That(buffers.Single(buffer => buffer.Name == "hits_items").Type, Is.EqualTo("Hit"));
        Assert.That(buffers.Single(buffer => buffer.Name == "hits_last").Source, Is.EqualTo(buffers.FindIndex(buffer => buffer.Name == "hits_items")));
        Assert.That(buffers.Single(buffer => buffer.Name == "hits_tally").Stored, Is.True);
        Assert.That(build.Bundles.Single().Type, Is.EqualTo("Events<Hit>"));
    }

    [Test]
    public void AGenericBlockSaysWhatItHolds()
    {
        Assert.That(() => Compile(Generic.Replace("Events<Hit> hits;", "Events hits;")), Throws.Exception.With.Message.Contains("say what hits holds"));
    }

    private const string Placed = """
        import xanadu;

        [Size(256)] World w;
        [Size(32)] Slots spare;

        [Pass(64, over: 256)]
        void step(uint i)
        {
            Entity e = w.spawn();
            uint slot;
            if (spare.take(slot))
                w.despawn(e);
        }

        void graph() { step(); }
        """;

    [Test]
    public void ABlockInABlockLaysItsListsByTheirPath()
    {
        StackBuild build = Compile(Placed).Build!.Shape;
        List<BuildBuffer> buffers = [.. build.Buffers];

        Assert.That(buffers.Select(buffer => buffer.Name), Is.EqualTo(new[]
            { "w_generations", "w_places_given", "w_places_tally", "w_born", "w_died", "w_tally", "w_live_items", "w_live_tally", "spare_given", "spare_tally" }));
        Assert.That(buffers.Single(buffer => buffer.Name == "w_born").Type, Is.EqualTo("Entity"));
        Assert.That(buffers.Single(buffer => buffer.Name == "w_places_given"), Has.Property("Type").EqualTo("uint").And.Property("Count").EqualTo(256));
        Assert.That(buffers.Single(buffer => buffer.Name == "spare_given").Count, Is.EqualTo(32));
        Assert.That(buffers.Where(buffer => buffer.Name.StartsWith("w_", System.StringComparison.Ordinal)).All(buffer => buffer.Bundle == "w"), Is.True);
    }

    private const string Meshed = """
        import xanadu;

        [Cached] [Size(4)] Meshes pool;

        [Pass(128, over: 4 * 128)]
        void make(uint i) { pool.grid(Sphere(100), pool.page(i, 1), uint2(8)); }

        [MeshDraw(128, 128, shade: look, copies: pool)]
        MeshPart shown(MeshPart m) { return pool.pulled(m, Placement3(), Camera(900)); }

        float4 look(ItemInput i) { return float4(1); }

        void graph() { make(); shown(frame); }
        """;

    [Test]
    public void ACachedBlocksListsAreCached()
    {
        List<BuildBuffer> buffers = [.. Compile(Meshed).Build!.Shape.Buffers];

        Assert.That(buffers.Select(buffer => buffer.Name), Is.EqualTo(new[] { "pool_corners", "pool_triangles", "pool_pages", "pool_book" }));
        Assert.That(buffers.All(buffer => buffer.Cached), Is.True);
        Assert.That(buffers.Single(buffer => buffer.Name == "pool_corners").Count, Is.EqualTo(4 * 128));
        Assert.That(buffers.Single(buffer => buffer.Name == "pool_book").Count, Is.EqualTo(5));
    }

    [Test]
    public void ADrawCopiesByTheBlocksCountedPart()
    {
        StackBuild build = Compile(Meshed).Build!.Shape;
        BuildPass shown = build.Passes.Single(pass => pass.Name == "shown");

        Assert.That(build.Buffers[shown.CopiesBuffer].Name, Is.EqualTo("pool_book"));
    }

    [Test]
    public void ABlockThatChangesEveryFrameIsNeverCached()
    {
        Assert.That(() => Compile(Graph.Replace("[Size(8, 8)] Field small;", "[Cached] [Size(8, 8)] Field small;")),
            Throws.Exception.With.Message.Contains("never [Cached]"));
    }

    [Test]
    public void ADrawByABlockWithNoCountIsRefused()
    {
        string wrong = Graph.Replace("void graph()", """
            [Draw(1, 1, shade: look, copies: small)]
            ItemVertex shown(ItemVertex v) { return v; }
            float4 look(ItemInput i) { return float4(1); }
            void graph()
            """).Replace("small.spread(1, 0.5);", "small.spread(1, 0.5); shown(frame);");
        Assert.That(() => Compile(wrong), Throws.Exception.With.Message.Contains("no count to size by"));
    }
}
