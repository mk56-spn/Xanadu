using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Indirect compute dispatches: <c>[Pass(threads, over: count)]</c> and <c>[Pass(threads, groups: count)]</c> sized on the GPU.</summary>
[TestFixture]
public sealed class IndirectComputeTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("indirect", ShaderStack.Compose("indirect", [new StackFile("graph.slang", source)]));

    [Test]
    public void OverStoredUintResolvesOverBufferAndGraphEdge()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            Stored<uint> count;
            [Size(64)] List<float> bars;

            [Pass(1, groups: 1)]
            void seed(uint i) { count = 24; }

            [Pass(32, over: count)]
            void fill(uint i) { bars[i] = float(i) / 24.0; }

            void graph()
            {
                seed();
                fill();
            }
            """);

        CompiledBuild build = compiled.Build!;
        CompiledPass fill = build.Passes.Single(p => p.Name == "fill");
        Assert.That(fill.Indirect, Is.True);
        Assert.That(fill.OverBuffer, Is.GreaterThanOrEqualTo(0));
        Assert.That(fill.GroupsBuffer, Is.EqualTo(-1));
        Assert.That(build.Shape.Buffers[fill.OverBuffer].Name, Is.EqualTo("count"));

        GraphPlan plan = GraphPlan.Of(compiled);
        Assert.That(plan.Nodes.Count(n => n.Kind == NodeKind.Compute), Is.EqualTo(2));

        StackGraph graph = StackGraph.Of(compiled);
        GraphPass pass = graph.Passes.Single(p => p.Name == "fill");
        Assert.That(pass.Indirect, Is.True);
        Assert.That(pass.Threads, Is.EqualTo(0));
        int passIndex = graph.Passes.ToList().IndexOf(pass);
        int countIndex = graph.Resources.ToList().FindIndex(r => r.Name == "count");
        Assert.That(graph.Edges.Any(e => e.Pass == passIndex && e.Resource == countIndex && e.Access.HasFlag(GraphAccess.Read)), Is.True);
    }

    [Test]
    public void OverGatheredResolvesToItsTallyBuffer()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Size(64)] Gathered<float> items;
            [Size(64)] List<float> doubled;

            [Pass(1, groups: 1)]
            void reset(uint i) { items.clear(); }

            [Pass(32, over: 16)]
            void emit(uint i) { items.add(float(i)); }

            [Pass(32, over: items)]
            void doubleIt(uint i) { doubled[i] = items[i] * 2.0; }

            void graph()
            {
                reset();
                emit();
                doubleIt();
            }
            """);

        CompiledBuild build = compiled.Build!;
        CompiledPass pass = build.Passes.Single(p => p.Name == "doubleIt");
        Assert.That(pass.Indirect, Is.True);
        Assert.That(build.Shape.Buffers[pass.OverBuffer].Name, Is.EqualTo("items_tally"));
    }

    [Test]
    public void GroupsListUintResolvesGroupsBufferAndGraphEdge()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Size(4)] List<uint> gcount;
            [Size(128)] List<float> bars;

            [Pass(1, groups: 1)]
            void seed(uint i) { gcount[0] = 2; }

            [Pass(32, groups: gcount)]
            void work(uint i) { bars[i] = 1.0; }

            void graph()
            {
                seed();
                work();
            }
            """);

        CompiledBuild build = compiled.Build!;
        CompiledPass work = build.Passes.Single(p => p.Name == "work");
        Assert.That(work.Indirect, Is.True);
        Assert.That(work.OverBuffer, Is.EqualTo(-1));
        Assert.That(build.Shape.Buffers[work.GroupsBuffer].Name, Is.EqualTo("gcount"));

        StackGraph graph = StackGraph.Of(compiled);
        int passIndex = graph.Passes.ToList().FindIndex(p => p.Name == "work");
        int countIndex = graph.Resources.ToList().FindIndex(r => r.Name == "gcount");
        Assert.That(graph.Edges.Any(e => e.Pass == passIndex && e.Resource == countIndex && e.Access.HasFlag(GraphAccess.Read)), Is.True);
    }

    [Test]
    public void NonUintBufferIsRejected()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile("""
            import xanadu;

            [Size(8)] List<float> weights;

            [Pass(32, over: weights)]
            void bad(uint i) { weights[i] = 0.0; }

            void graph() { bad(); }
            """));
        Assert.That(problem!.Message, Does.Contain("holds uints"));
    }
}
