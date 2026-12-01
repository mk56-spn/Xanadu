using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Passes the GPU picks: a <c>Commands</c> block a pass writes, run by <c>next.run(a, b)</c> in graph().</summary>
[TestFixture]
public sealed class PickedPassTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("picked", ShaderStack.Compose("picked", [new StackFile("graph.slang", source)]));

    private static string Graph(string run, string cool = "void cool(uint i)") => $$"""
        import xanadu;

        [Size(64)] List<float> bars;
        [Size(2)] Commands next;

        [Pass(1, groups: 1)]
        void pick(uint i) { next.set(0, 1, uint3(2, 1, 1)); next.use(1); }

        [Pass(32, groups: 2)]
        {{cool}} { bars[i] = 0.25; }

        [Pass(32, groups: 2)]
        void warm(uint i) { bars[i] = 0.75; }

        void graph()
        {
            pick();
            {{run}}
        }
        """;

    [Test]
    public void ARunIsOneRunOverItsCommandsAndPasses()
    {
        StackBuild build = Compile(Graph("next.run(cool, warm);")).Build!.Shape;
        var runs = new List<StackBuild.Run>();
        build.Walk(_ => null, runs);

        Assert.That(runs, Has.Count.EqualTo(2));
        StackBuild.Run picked = runs[1];
        Assert.That(picked.Picked, Is.True);
        Assert.That(build.Buffers[picked.Commands].Name, Is.EqualTo("next_words"));
        Assert.That(build.Buffers[picked.Commands].Count, Is.EqualTo(BuildPicked.Header + 2 * BuildPicked.Stride));
        Assert.That(picked.PickedCount, Is.EqualTo(2));
        Assert.That(build.Passes[picked.PickedPass(0)].Name, Is.EqualTo("cool"));
        Assert.That(build.Passes[picked.PickedPass(1)].Name, Is.EqualTo("warm"));
        Assert.That(build.PickedSets, Has.Count.EqualTo(1));
    }

    [Test]
    public void APassTakingArgumentsCantBePicked()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile(Graph("next.run(cool, warm);", "void cool(uint i, uint k)")));
        Assert.That(problem!.Message, Does.Contain("takes arguments"));
    }

    [Test]
    public void OnlyTheStacksOwnPassesArePicked()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile(Graph("next.run(cool, nothing);")));
        Assert.That(problem!.Message, Does.Contain("nothing isn't one"));
    }

    [Test]
    public void PickedPassesTouchingDifferentImagesShareOneBindingLayout()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Size(16, 16)] Image<float4> left;
            [Size(16, 16)] Image<float4> right;
            [Size(1)] Commands next;

            [Pass(1, groups: 1)]
            void pick(uint i) { next.set(0, 0, uint3(1, 1, 1)); next.use(1); }

            [Pass(16, groups: 1)]
            void fillLeft(uint i) { left[uint2(i, 0)] = float4(1, 0, 0, 1); }

            [Pass(16, groups: 1)]
            void fillRight(uint i) { right[uint2(i, 0)] = float4(0, 0, 1, 1); }

            void graph()
            {
                pick();
                next.run(fillLeft, fillRight);
            }
            """);

        CompiledBuild build = compiled.Build!;
        CompiledPass a = build.Passes.Single(p => p.Name == "fillLeft");
        CompiledPass b = build.Passes.Single(p => p.Name == "fillRight");
        Assert.That(a.Images, Is.EqualTo(b.Images));
        Assert.That(a.Images, Has.Length.EqualTo(2));
        Assert.That(a.ImageAccess[0].HasFlag(GraphAccess.Write), Is.True);
        Assert.That(a.ImageAccess[1], Is.EqualTo((GraphAccess)0));
        Assert.That(b.ImageAccess[0], Is.EqualTo((GraphAccess)0));
        Assert.That(b.ImageAccess[1].HasFlag(GraphAccess.Write), Is.True);

        StackGraph graph = StackGraph.Of(compiled);
        GraphPass picked = graph.Passes.Single(p => p.Picked);
        int passIndex = graph.Passes.ToList().IndexOf(picked);
        int leftIdx = graph.Resources.ToList().FindIndex(r => r.Name == "left");
        int rightIdx = graph.Resources.ToList().FindIndex(r => r.Name == "right");
        Assert.That(graph.Edges.Any(e => e.Pass == passIndex && e.Resource == leftIdx && e.Access.HasFlag(GraphAccess.Write)), Is.True);
        Assert.That(graph.Edges.Any(e => e.Pass == passIndex && e.Resource == rightIdx && e.Access.HasFlag(GraphAccess.Write)), Is.True);
    }

    [Test]
    public void PickedPixelsPassesAreItemScopedAndShareImagesAndSamplers()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            Image<float4> src;
            Image<float4> dst;
            [Size(1)] Commands next;

            [Pixels]
            void seed(ItemInput i) { src[group.pixel] = float4(i.uv, 0, 1); }

            [Pass(1, groups: 1)]
            void pick(uint i) { next.set(0, 0, uint3(8, 8, 1)); next.use(1); }

            [Pixels]
            void soft(ItemInput i) { dst[group.pixel] = sampled(src, float2(group.pixel) + 0.5, i.rest.size); }

            [Pixels]
            void flat(ItemInput i) { dst[group.pixel] = float4(1, 0.5, 0, 1); }

            void graph()
            {
                seed();
                pick();
                next.run(soft, flat);
                present(dst);
            }
            """);

        CompiledBuild build = compiled.Build!;
        CompiledPass soft = build.Passes.Single(p => p.Name == "soft");
        CompiledPass flat = build.Passes.Single(p => p.Name == "flat");
        Assert.That(soft.Images, Is.EqualTo(flat.Images));
        Assert.That(soft.Sampled, Is.EqualTo(flat.Sampled));
        Assert.That(flat.Sampled, Has.Length.EqualTo(1));

        GraphPlan plan = GraphPlan.Of(compiled);
        GraphNode node = plan.Nodes.Single(n => n.Call.Picked);
        Assert.That(node.Kind, Is.EqualTo(NodeKind.Pixels));
        Assert.That(node.Scope, Is.EqualTo(NodeScope.Item));

        StackGraph graph = StackGraph.Of(compiled);
        GraphPass picked = graph.Passes.Single(p => p.Picked);
        Assert.That(picked.Kind, Is.EqualTo(NodeKind.Pixels));
        int passIndex = graph.Passes.ToList().IndexOf(picked);
        int srcIdx = graph.Resources.ToList().FindIndex(r => r.Name == "src");
        int dstIdx = graph.Resources.ToList().FindIndex(r => r.Name == "dst");
        Assert.That(graph.Edges.Any(e => e.Pass == passIndex && e.Resource == srcIdx && e.Access.HasFlag(GraphAccess.Read)), Is.True);
        Assert.That(graph.Edges.Any(e => e.Pass == passIndex && e.Resource == dstIdx && e.Access.HasFlag(GraphAccess.Write)), Is.True);
    }

    [Test]
    public void MixingPassAndPixelsInOneRunIsRejected()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile("""
            import xanadu;

            Image<float4> dst;
            [Size(1)] Commands next;

            [Pass(32, groups: 1)]
            void a(uint i) { }

            [Pixels]
            void b(ItemInput i) { dst[group.pixel] = float4(1); }

            void graph() { next.run(a, b); }
            """));
        Assert.That(problem!.Message, Does.Contain("can't mix"));
    }

    [Test]
    public void PickedDrawsUnifyLayoutsAndRecordGraphEdges()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            Image<float4> src;
            Image<float4> dst;
            [Size(2)] Commands next;

            [Pixels]
            void seed(ItemInput i) { src[group.pixel] = float4(i.uv, 0, 1); }

            [Pass(1, groups: 1)]
            void pick(uint i)
            {
                next.draw(0, 0, 6, 1);
                next.draw(1, 1, 6, 1);
                next.use(2);
            }

            float4 shadeA(ItemInput i) => sampled(src, float2(group.pixel) + 0.5, float2(256, 256));
            [Draw(shade: shadeA)]
            ItemVertex drawA(ItemVertex v) => v;

            float4 shadeB(ItemInput i) => float4(1, 0, 0, 1);
            [Draw(shade: shadeB)]
            ItemVertex drawB(ItemVertex v) => v;

            void graph()
            {
                seed();
                pick();
                next.run(drawA, drawB)(dst);
                present(dst);
            }
            """);

        CompiledBuild build = compiled.Build!;
        CompiledPass drawA = build.Passes.Single(p => p.Name == "drawA");
        CompiledPass drawB = build.Passes.Single(p => p.Name == "drawB");
        Assert.That(drawA.Drawn!.Sampled, Is.EqualTo(drawB.Drawn!.Sampled));
        Assert.That(drawB.Drawn.Sampled, Has.Length.EqualTo(1));

        GraphPlan plan = GraphPlan.Of(compiled);
        GraphNode node = plan.Nodes.Single(n => n.Call.Picked);
        Assert.That(node.Kind, Is.EqualTo(NodeKind.Draw));
        Assert.That(node.Place, Is.EqualTo(NodePlace.Prelude));
        Assert.That(node.Call.OntoFrame, Is.False);

        StackGraph graph = StackGraph.Of(compiled);
        GraphPass picked = graph.Passes.Single(p => p.Picked);
        Assert.That(picked.Kind, Is.EqualTo(NodeKind.Draw));
        int passIndex = graph.Passes.ToList().IndexOf(picked);
        int srcIdx = graph.Resources.ToList().FindIndex(r => r.Name == "src");
        int dstIdx = graph.Resources.ToList().FindIndex(r => r.Name == "dst");
        Assert.That(graph.Edges.Any(e => e.Pass == passIndex && e.Resource == srcIdx && e.Access.HasFlag(GraphAccess.Read)), Is.True);
        Assert.That(graph.Edges.Any(e => e.Pass == passIndex && e.Resource == dstIdx && e.Access.HasFlag(GraphAccess.Write)), Is.True);
    }

    [Test]
    public void PickedExitDrawsTargetFrame()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Size(2)] Commands next;

            [Pass(1, groups: 1)]
            void pick(uint i)
            {
                next.draw(0, 0, 6, 1);
                next.use(1);
            }

            float4 shadeA(ItemInput i) => float4(1, 0, 0, 1);
            [Draw(shade: shadeA)]
            ItemVertex drawA(ItemVertex v) => v;

            float4 shadeB(ItemInput i) => float4(0, 0, 1, 1);
            [Draw(shade: shadeB)]
            ItemVertex drawB(ItemVertex v) => v;

            void graph()
            {
                pick();
                next.run(drawA, drawB)(frame);
            }
            """);

        GraphPlan plan = GraphPlan.Of(compiled);
        GraphNode node = plan.Nodes.Single(n => n.Call.Picked);
        Assert.That(node.Kind, Is.EqualTo(NodeKind.Draw));
        Assert.That(node.Place, Is.EqualTo(NodePlace.Exit));
        Assert.That(node.Call.OntoFrame, Is.True);
    }

    [Test]
    public void MixingDrawAndComputeInOneRunIsRejected()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile("""
            import xanadu;

            [Size(1)] Commands next;

            [Pass(32, groups: 1)]
            void a(uint i) { }

            float4 shadeB(ItemInput i) => float4(1);
            [Draw(shade: shadeB)]
            ItemVertex b(ItemVertex v) => v;

            void graph() { next.run(a, b)(frame); }
            """));
        Assert.That(problem!.Message, Does.Contain("can't mix"));
    }
}
