using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A stack's plan: its lists are sized from its constants, its systems compile one entry each and bind only the lists
/// they touch, and the plan runs on the CPU in its order, rounds and conditions.
/// </summary>
[TestFixture]
public sealed class StackBuildTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private const string Sort = """
        import xanadu;

        const uint N = 1024;
        const uint BLOCK = 256;

        list uint keys[2 * N];
        list uint counts[N / BLOCK * 256];
        list float4 balls[N];

        uniform bool spin;

        groupshared uint shared[BLOCK];

        system seed each i < N in groups of 256 writes keys { keys[i] = N - i; }

        system count after seed repeat round < 4 each i in N / BLOCK groups of BLOCK reads keys writes counts
        {
            shared[dispatch.thread] = (keys[i] >> (round * 8)) & 0xFF;
            GroupMemoryBarrierWithGroupSync();
            counts[dispatch.group * 256 + dispatch.thread] = shared[dispatch.thread];
        }

        system turn when spin each i < N writes balls { balls[i] = float4(i, 0, 0, time); }

        """;

    private const string Shade = """
        import xanadu;

        float4 shade(ItemInput i) { return float4(balls[0].xyz, 1); }

        """;

    private static string Body(string build, string shade = Shade) =>
        ShaderStack.Compose("s", [new StackFile("build.xs", build), new StackFile("shade.xs", shade)]);

    private static string Lone(string graph) => ShaderStack.Compose("s", [new StackFile("graph.xs", graph)]);

    [Test]
    public void ListsAreSizedFromTheStacksConstants()
    {
        CompiledBuild build = SlangShaders.CompileEffectBody("s", Body(Sort)).Build!;

        Assert.That(build.Shape.Buffers, Has.Count.EqualTo(3));
        Assert.That(build.Bytes, Is.EqualTo((long[])[2 * 1024 * 4, 1024 * 4, 1024 * 16]));
    }

    [Test]
    public void EachSystemBindsOnlyTheListsItTouches()
    {
        CompiledBuild build = SlangShaders.CompileEffectBody("s", Body(Sort)).Build!;
        int Of(string name) => build.Shape.Passes.ToList().FindIndex(pass => pass.Name == name);

        Assert.That(build.Passes[Of("seed")].Buffers, Is.EqualTo((int[])[0]));
        Assert.That(build.Passes[Of("count")].Buffers, Is.EqualTo((int[])[0, 1]));
        Assert.That(build.Passes[Of("turn")].Buffers, Is.EqualTo((int[])[2]));
        Assert.That(build.Passes[Of("count")].Threads, Is.EqualTo(256));
    }

    [Test]
    public void ShadeReachesTheListsItReadsAndBindsNoUnusedGlobals()
    {
        CompiledShader compiled = SlangShaders.CompileEffectBody("s", Body(Sort));

        Assert.That(compiled.StackBuffers, Is.EqualTo((int[])[2]));
        Assert.That(compiled.Reached, Is.True);
        Assert.That(compiled.StorageBuffers, Is.EqualTo(0));
    }

    [Test]
    public void ThePlanRunsInItsOrderWithItsRoundsAndConditions()
    {
        StackBuild build = SlangShaders.CompileEffectBody("s", Body(Sort)).Build!.Shape;
        var on = new List<StackBuild.Run>();
        var off = new List<StackBuild.Run>();
        string[] names = [.. build.Passes.Select(pass => pass.Name)];

        build.Walk(name => name == "spin" ? BuildValue.Of(true) : null, on);
        build.Walk(name => name == "spin" ? BuildValue.Of(false) : null, off);

        Assert.That(on.Select(run => names[run.Pass]), Is.EqualTo((string[])["seed", "count", "count", "count", "count", "turn"]));
        Assert.That(on.Where(run => names[run.Pass] == "count").Select(run => run.Values[0]), Is.EqualTo((uint[])[0, 1, 2, 3]));
        Assert.That(off, Has.Count.EqualTo(5));
        // each i < N is a thread each, rounded up to whole groups; in g groups of k is taken as written.
        Assert.That(on[0].Groups, Is.EqualTo(4u));
        Assert.That(on[0].Over, Is.EqualTo(1024u));
        Assert.That(on[1].Groups, Is.EqualTo(4u));
        Assert.That(on[5].Groups, Is.EqualTo(16u));
    }

    [Test]
    public void AGriddedDeformIsRefusedInAStackThatWorksInTheItemsBox()
    {
        const string graph = "import xanadu;\nimage float4 shown;\nsystem paint each pixel px in shown { px.value = 1; }\npresent(shown);\n";
        const string deform = "import xanadu;\n[Grid(8, 8)]\nItemVertex deform(ItemVertex v) { return v; }\n";
        string body = ShaderStack.Compose("s", [new StackFile("graph.xs", graph), new StackFile("bend.xs", deform)]);
        var error = Assert.Throws<InvalidOperationException>(() => SlangShaders.CompileEffectBody("s", body))!;

        Assert.That(error.Message, Does.StartWith("s/bend.xs(2): error:").And.Contain("drop the [Grid]"));
    }

    [Test]
    public void AGriddedDeformAloneIsADrawOverItsCells()
    {
        const string shade = "import xanadu;\n[Grid(4, 3)]\nItemVertex deform(ItemVertex v) { v.position.y += sin(v.uv.x * 6) * 8; return v; }\nfloat4 shade(ItemInput i) { return float4(i.uv, 0, 1); }\n";
        BuildPass drawn = SlangShaders.CompileEffectBody("s", Lone(shade)).Build!.Shape.Passes.Single();

        Assert.That((drawn.Draw!.Value.Across, drawn.Draw.Value.Down), Is.EqualTo((4, 3)));
    }

    [Test]
    public void SlangsErrorsInASystemLandOnItsOwnLine()
    {
        string wrong = Sort.Replace("keys[i] = N - i;", "keys[i] = nope;");
        Exception error = Assert.Catch(() => SlangShaders.CompileEffectBody("s", Body(wrong)))!;

        List<SlangProblem> problems = SlangProblems.Parse(error.Message, ShaderStack.Label("s", "build.xs"));
        Assert.That(problems, Has.Count.GreaterThan(0));
        Assert.That(problems[0].Line, Is.EqualTo(14));
    }

    [Test]
    public void AListWhoseSizeTheCpuCantWorkOutIsRefused()
    {
        string wrong = Sort.Replace("list uint keys[2 * N];", "list uint keys[2 * M];");
        var error = Assert.Throws<InvalidOperationException>(() => SlangShaders.CompileEffectBody("s", Body(wrong)))!;

        Assert.That(error.Message, Does.StartWith("s/build.xs(6): error:").And.Contain("M"));
    }

    [Test]
    public void AListWithEmptyBracketsIsTheHostsToSizeAndStartsAtOneRow()
    {
        string sized = Sort.Replace("list uint keys[2 * N];", "list uint keys[];");
        CompiledBuild build = SlangShaders.CompileEffectBody("s", Body(sized)).Build!;

        Assert.That(build.Shape.Buffers[0].HostSized, Is.True);
        Assert.That(build.Bytes[0], Is.EqualTo(4));
        Assert.That(build.Shape.Buffers[1].HostSized, Is.False);
    }

    [Test]
    public void CommaSeparatedConstantsEvaluateInSizesAndDomains()
    {
        const string graph = """
            import xanadu;
            const uint Torches = 32, PieceLamps = 16, Beacons = 25;
            const uint Total = Torches + PieceLamps + Beacons;
            list float lamps[Total];
            system light each i < Total writes lamps { lamps[i] = float(i); }
            """;
        CompiledBuild build = SlangShaders.CompileEffectBody("s", Body(graph, "import xanadu;\nfloat4 shade(ItemInput i) => float4(lamps[0]);\n")).Build!;

        Assert.That(build.Shape.Buffers[0].Count, Is.EqualTo(73));
        Assert.That(build.Shape.Constant("Total")?.Long, Is.EqualTo(73));
    }

    [Test]
    public void DisjointFrameImagesAliasOneTexture()
    {
        const string graph = """
            import xanadu;
            image float4 a;
            image float4 b;
            image float4 c;

            system makeA each pixel px in a { px.value = float4(1, 0, 0, 1); }
            system makeB each pixel px in b reads a { px.value = a[px.at] * 0.5; }
            system makeC each pixel px in c reads b { px.value = b[px.at] * 2.0; }

            present(c);
            """;
        GraphPlan plan = GraphPlan.Of(SlangShaders.CompileEffectBody("s", Lone(graph)));

        // a lives [0..1], b lives [1..2], c lives [2..3]: c is strictly after a, so c aliases a.
        Assert.That(plan.Aliasing.Saved, Is.EqualTo(1));
        Assert.That(plan.Aliasing.AliasOf[0], Is.EqualTo(0));
        Assert.That(plan.Aliasing.AliasOf[1], Is.EqualTo(1));
        Assert.That(plan.Aliasing.AliasOf[2], Is.EqualTo(0));
        Assert.That(plan.Aliasing.ClearOnFirstUse[2], Is.False);
    }

    [Test]
    public void CacheDepsTracksOnlyUniformsReadByCachedSystems()
    {
        const string graph = """
            import xanadu;
            uniform float worldSeed;
            uniform float bloom;

            [Cached] list float baked[64];
            image float4 shown;

            system bake each i < 64 writes baked { baked[i] = worldSeed + float(i); }
            system show each pixel px in shown reads baked { px.value = float4(baked[0] * bloom, 0, 0, 1); }

            present(shown);
            """;
        GraphPlan plan = GraphPlan.Of(SlangShaders.CompileEffectBody("s", Lone(graph)));

        Assert.That(plan.Cache.Params, Is.EqualTo((string[])["worldSeed"]));
        Assert.That(plan.Cache.ReadsHostLists, Is.False);
    }
}
