using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Indirect dispatches: a system over a count the GPU keeps (<c>each i in count groups of 32</c>).</summary>
[TestFixture]
public sealed class IndirectComputeTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("indirect", ShaderStack.Compose("indirect", [new StackFile("graph.xs", source)]));

    [Test]
    public void GroupsOnAListResolveItsBufferAndGraphEdge()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            list uint gcount[4];
            list float bars[128];

            system seed once writes gcount { gcount[0] = 2; }
            system work each i in gcount groups of 32 reads gcount writes bars { bars[i] = 1.0; }

            float4 shade(ItemInput i) { return bars[0]; }
            """);

        CompiledBuild build = compiled.Build!;
        CompiledPass work = build.Passes.Single(p => p.Name == "work");
        Assert.That(work.Indirect, Is.True);
        Assert.That(work.OverBuffer, Is.EqualTo(-1));
        Assert.That(build.Shape.Buffers[work.GroupsBuffer].Name, Is.EqualTo("gcount"));
        Assert.That(GraphPlan.Of(compiled).Nodes.Count(n => n.Kind == NodeKind.Compute), Is.EqualTo(2));

        StackGraph graph = StackGraph.Of(compiled);
        GraphPass pass = graph.Passes.Single(p => p.Name == "work");
        Assert.That(pass.Indirect, Is.True);
        int passIndex = graph.Passes.ToList().IndexOf(pass);
        int countIndex = graph.Resources.ToList().FindIndex(r => r.Name == "gcount");
        Assert.That(graph.Edges.Any(e => e.Pass == passIndex && e.Resource == countIndex && e.Access.HasFlag(GraphAccess.Read)), Is.True);
    }

    [Test]
    public void ACountThatIsntUintsIsRefused()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile("""
            import xanadu;

            list float weights[8];

            system bad each i in weights groups of 32 writes weights { weights[i] = 0.0; }
            """));
        Assert.That(problem!.Message, Does.Contain("holds uints"));
    }
}
