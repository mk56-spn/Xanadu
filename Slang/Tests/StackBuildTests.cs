using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A BUILD brick: its buffers are sized from its constants, its passes compile one entry each
/// and bind only the buffers they touch, and its schedule runs on the CPU in the order written.
/// </summary>
[TestFixture]
public sealed class StackBuildTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private const string Sort = """
        import xanadu;

        static const uint N = 1024;
        static const uint BLOCK = 256;

        [Size(2 * N)] List<uint> keys;
        [Size(N / BLOCK * 256)] List<uint> counts;
        [Size(N)] globallycoherent List<float4> balls;

        uniform bool spin;

        groupshared uint shared[BLOCK];

        [Pass(256, over: N)]
        void seed(uint i) { keys[i] = N - i; }

        [Pass(BLOCK, groups: N / BLOCK)]
        void count(uint i, uint round)
        {
            shared[dispatch.thread] = (keys[i] >> (round * 8)) & 0xFF;
            GroupMemoryBarrierWithGroupSync();
            counts[dispatch.group * 256 + dispatch.thread] = shared[dispatch.thread];
        }

        [Pass(64, over: N)]
        void turn(uint i) { balls[i] = float4(i, 0, 0, time); }

        void build()
        {
            seed();
            for (uint round = 0; round < 4; round++)
                count(round);
            if (spin)
                turn();
        }

        """;

    private const string Shade = """
        import xanadu;

        float4 shade(ItemInput i) { return float4(balls[0].xyz, 1); }

        """;

    private static string Body(string build, string shade = Shade) =>
        ShaderStack.Compose("s", [new StackFile("build.slang", build), new StackFile("shade.slang", shade)]);

    [Test]
    public void BuffersAreSizedFromTheBricksConstants()
    {
        CompiledBuild build = SlangShaders.CompileEffectBody("s", Body(Sort)).Build!;

        Assert.That(build.Shape.Buffers, Has.Count.EqualTo(3));
        Assert.That(build.Bytes, Is.EqualTo((long[])[2 * 1024 * 4, 1024 * 4, 1024 * 16]));
    }

    [Test]
    public void EachPassBindsOnlyTheBuffersItTouches()
    {
        CompiledBuild build = SlangShaders.CompileEffectBody("s", Body(Sort)).Build!;

        Assert.That(build.Passes[0].Buffers, Is.EqualTo((int[])[0]));
        Assert.That(build.Passes[1].Buffers, Is.EqualTo((int[])[0, 1]));
        Assert.That(build.Passes[2].Buffers, Is.EqualTo((int[])[2]));
        Assert.That(build.Passes[1].Threads, Is.EqualTo(256));
    }

    [Test]
    public void ShadeReachesTheBuffersItReadsAndBindsNoUnusedGlobals()
    {
        CompiledShader compiled = SlangShaders.CompileEffectBody("s", Body(Sort));

        Assert.That(compiled.StackBuffers, Is.EqualTo((int[])[2]));
        Assert.That(compiled.Reached, Is.True);
        Assert.That(compiled.StorageBuffers, Is.EqualTo(0));
    }

    [Test]
    public void TheScheduleRunsInTheOrderWrittenWithItsLoopsAndIfs()
    {
        StackBuild build = SlangShaders.CompileEffectBody("s", Body(Sort)).Build!.Shape;
        var on = new List<StackBuild.Run>();
        var off = new List<StackBuild.Run>();

        build.Walk(name => name == "spin" ? BuildValue.Of(true) : null, on);
        build.Walk(name => name == "spin" ? BuildValue.Of(false) : null, off);

        Assert.That(on.Select(run => run.Pass), Is.EqualTo((int[])[0, 1, 1, 1, 1, 2]));
        Assert.That(on.Where(run => run.Pass == 1).Select(run => run.Values[0]), Is.EqualTo((uint[])[0, 1, 2, 3]));
        Assert.That(off, Has.Count.EqualTo(5));
        // over: N is a thread each, rounded up to whole groups; groups: is taken as written.
        Assert.That(on[0].Groups, Is.EqualTo(4u));
        Assert.That(on[0].Over, Is.EqualTo(1024u));
        Assert.That(on[1].Groups, Is.EqualTo(4u));
        Assert.That(on[5].Groups, Is.EqualTo(16u));
    }

    [Test]
    public void ACallWithTheWrongArgumentsIsRefusedWhereItIs()
    {
        string wrong = Sort.Replace("count(round);", "count();");
        var error = Assert.Throws<InvalidOperationException>(() => SlangShaders.CompileEffectBody("s", Body(wrong)))!;

        Assert.That(error.Message, Does.StartWith("s/build.slang(32): error:").And.Contain("count takes 1 argument"));
    }

    [Test]
    public void AGriddedDeformIsRefusedInAGraphThatWorksInTheItemsBox()
    {
        const string graph = "import xanadu;\nImage<float4> shown;\n[Pixels(8, 8)]\nvoid paint(ItemInput i, Canvas canvas) { shown[group.pixel] = 1; }\nvoid graph() { paint(); present(shown); }\n";
        const string deform = "import xanadu;\n[Grid(8, 8)]\nItemVertex deform(ItemVertex v) { return v; }\n";
        string body = ShaderStack.Compose("s", [new StackFile("graph.slang", graph), new StackFile("bend.slang", deform)]);
        var error = Assert.Throws<InvalidOperationException>(() => SlangShaders.CompileEffectBody("s", body))!;

        Assert.That(error.Message, Does.StartWith("s/bend.slang(2): error:").And.Contain("drop the [Grid]"));
    }

    [Test]
    public void CallingWhatIsntAPassIsRefused()
    {
        string wrong = Sort.Replace("seed();", "seeds();");
        var error = Assert.Throws<InvalidOperationException>(() => SlangShaders.CompileEffectBody("s", Body(wrong)))!;

        Assert.That(error.Message, Does.StartWith("s/build.slang(30): error:").And.Contain("seeds isn't a pass"));
    }

    [Test]
    public void SlangsErrorsInAPassLandOnItsOwnLine()
    {
        string wrong = Sort.Replace("keys[i] = N - i;", "keys[i] = nope;");
        Exception error = Assert.Catch(() => SlangShaders.CompileEffectBody("s", Body(wrong)))!;

        List<SlangProblem> problems = SlangProblems.Parse(error.Message, ShaderStack.Label("s", "build.slang"));
        Assert.That(problems, Has.Count.GreaterThan(0));
        Assert.That(problems[0].Line, Is.EqualTo(15));
    }

    [Test]
    public void ABufferWithoutASizeTheCpuKnowsIsRefused()
    {
        string wrong = Sort.Replace("[Size(2 * N)]", "[Size(2 * M)]");
        var error = Assert.Throws<InvalidOperationException>(() => SlangShaders.CompileEffectBody("s", Body(wrong)))!;

        Assert.That(error.Message, Does.StartWith("s/build.slang(6): error:").And.Contain("'M'"));
    }

    [Test]
    public void AListWithNoSizeIsTheHostsToSizeAndStartsAtOneElement()
    {
        string sized = Sort.Replace("[Size(2 * N)] List<uint> keys;", "[Host] List<uint> keys;");
        CompiledBuild build = SlangShaders.CompileEffectBody("s", Body(sized)).Build!;

        Assert.That(build.Shape.Buffers[0].HostSized, Is.True);
        Assert.That(build.Bytes[0], Is.EqualTo(4));
        Assert.That(build.Shape.Buffers[1].HostSized, Is.False);
    }

    [Test]
    public void AListWithNoSizeTakesNothingButHost()
    {
        string cached = Sort.Replace("[Size(2 * N)] List<uint> keys;", "[Cached] List<uint> keys;");
        var error = Assert.Throws<InvalidOperationException>(() => SlangShaders.CompileEffectBody("s", Body(cached)))!;

        Assert.That(error.Message, Does.Contain("sized by the host at run time"));
    }

    [Test]
    public void AFunctionNamedLikeAListIsRefused()
    {
        const string graph = "import xanadu;\n[Size(64)] List<float> heights;\nfloat heights(uint i) { return i; }\n"
                             + "[Pass(64, over: 64)] void grow(uint i) { }\nvoid graph() { grow(); }\n";
        var error = Assert.Throws<InvalidOperationException>(() => SlangShaders.CompileEffectBody("s", Body(graph)))!;

        Assert.That(error.Message, Does.Contain("heights is already something the graph keeps; give this function another name."));
    }

    [Test]
    public void ALocalNamedLikeAListIsRefusedButAFieldIsNot()
    {
        const string graph = "import xanadu;\nstruct Dot { float heights; };\n[Size(64)] List<float> heights;\n"
                             + "[Pass(64, over: 64)] void grow(uint i) { float heights = 1; }\nvoid graph() { grow(); }\n";
        var error = Assert.Throws<InvalidOperationException>(() => SlangShaders.CompileEffectBody("s", Body(graph)))!;

        Assert.That(error.Message, Does.StartWith("s/build.slang(4): error:").And.Contain("give this variable another name"));
    }

    [Test]
    public void CommaSeparatedStaticConstsEvaluateInSizesAndPasses()
    {
        const string graph = """
            import xanadu;
            static const uint Torches = 32, PieceLamps = 16, Beacons = 25;
            static const uint Total = Torches + PieceLamps + Beacons;
            [Size(Total)] List<float> lamps;
            [Pass(64, over: Total)] void light(uint i) { lamps[i] = float(i); }
            void graph() { light(); }
            """;
        CompiledBuild build = SlangShaders.CompileEffectBody("s", Body(graph, "import xanadu;\nfloat4 shade(ItemInput i) => float4(lamps[0]);\n")).Build!;

        Assert.That(build.Shape.Buffers[0].Count, Is.EqualTo(73));
        Assert.That(build.Shape.Constant("Total")?.Long, Is.EqualTo(73));
    }

    [Test]
    public void DrawAndMeshDrawAcceptScalarArguments()
    {
        const string graph = """
            import xanadu;
            [DepthStencil] Image<float> gDepth;
            Image<float4> lit;

            uint2 volCounts(uint slot) => uint2(3, 1);

            [StencilVolume]
            [MeshDraw(3, 1, counts: volCounts, copies: 2)]
            MeshPart volume(MeshPart m, uint slot)
            {
                m.corner.position = float2(float(slot), 0);
                m.triangle = uint3(0, 1, 2);
                return m;
            }

            [StencilEqual]
            [Draw(shade: shadeSlot, blend: add)]
            ItemVertex light(ItemVertex v, uint slot, float gain) => v;

            float4 shadeSlot(ItemInput i, uint slot, float gain) => float4(float(slot) * gain, 0, 0, 1);

            void graph()
            {
                for (uint s = 0; s < 3; s++)
                {
                    volume(gDepth, s);
                    light(lit, depth: gDepth, s, 0.5);
                }
                present(lit);
            }
            """;
        CompiledBuild build = SlangShaders.CompileEffectBody("s", ShaderStack.Compose("s", [new StackFile("graph.slang", graph)])).Build!;
        var runs = new List<StackBuild.Run>();
        build.Shape.Walk(_ => null, runs);

        Assert.That(runs, Has.Count.EqualTo(7));
        Assert.That(runs[0].DrawArg(0), Is.EqualTo(0u));
        Assert.That(runs[1].DrawArg(0), Is.EqualTo(0u));
        Assert.That(BitConverter.UInt32BitsToSingle(runs[1].DrawArg(1)), Is.EqualTo(0.5f));
        Assert.That(runs[4].DrawArg(0), Is.EqualTo(2u));
        Assert.That(runs[5].DrawArg(0), Is.EqualTo(2u));
    }

    [Test]
    public void DisjointTransientFrameImagesAliasOneTexture()
    {
        const string graph = """
            import xanadu;
            Image<float4> a;
            Image<float4> b;
            Image<float4> c;

            [Pixels] void makeA(ItemInput i) { a[group.pixel] = float4(1, 0, 0, 1); }
            [Pixels] void makeB(ItemInput i) { b[group.pixel] = a[group.pixel] * 0.5; }
            [Pixels] void makeC(ItemInput i) { c[group.pixel] = b[group.pixel] * 2.0; }

            void graph()
            {
                makeA();
                makeB();
                makeC();
                present(c);
            }
            """;
        CompiledShader compiled = SlangShaders.CompileEffectBody("s", ShaderStack.Compose("s", [new StackFile("graph.slang", graph)]));
        GraphPlan plan = GraphPlan.Of(compiled);

        // a lives [0..1], b lives [1..2], c lives [2..3]: c is strictly after a, so c aliases a!
        Assert.That(plan.Aliasing.Saved, Is.EqualTo(1));
        Assert.That(plan.Aliasing.AliasOf[0], Is.EqualTo(0));
        Assert.That(plan.Aliasing.AliasOf[1], Is.EqualTo(1));
        Assert.That(plan.Aliasing.AliasOf[2], Is.EqualTo(0));
        Assert.That(plan.Aliasing.ClearOnFirstUse[2], Is.False); // makeC is write-only [Pixels] with clear 0
    }

    [Test]
    public void CacheDepsTracksOnlyUniformsReadByCachedPasses()
    {
        const string graph = """
            import xanadu;
            uniform float worldSeed;
            uniform float bloom;

            [Cached] [Size(64)] List<float> baked;
            Image<float4> shown;

            [Pass(64, over: 64)] void bake(uint i) { baked[i] = worldSeed + float(i); }
            [Pixels] void show(ItemInput i) { shown[group.pixel] = float4(baked[0] * bloom, 0, 0, 1); }

            void graph()
            {
                bake();
                show();
                present(shown);
            }
            """;
        CompiledShader compiled = SlangShaders.CompileEffectBody("s", ShaderStack.Compose("s", [new StackFile("graph.slang", graph)]));
        GraphPlan plan = GraphPlan.Of(compiled);

        Assert.That(plan.Cache.Params, Is.EqualTo((string[])["worldSeed"]));
        Assert.That(plan.Cache.ReadsHostLists, Is.False);
    }
}
