using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Systems the GPU picks: a <c>Commands</c> block a system fills launches them (<c>launched by next</c>) as one run.</summary>
[TestFixture]
public sealed class PickedPassTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("picked", ShaderStack.Compose("picked", [new StackFile("graph.xs", source)]));

    private const string Graph = """
        import xanadu;

        list float bars[64];
        block Commands next[2];

        system pick once writes next { next.set(0, 1, uint3(2, 1, 1)); next.use(1); }
        system cool launched by next each i < 64 in groups of 32 writes bars { bars[i] = 0.25; }
        system warm launched by next each i < 64 in groups of 32 writes bars { bars[i] = 0.75; }

        float4 shade(ItemInput i) { return bars[0]; }
        """;

    [Test]
    public void ARunIsOneRunOverItsCommandsAndSystems()
    {
        StackBuild build = Compile(Graph).Build!.Shape;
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
    public void PickedSystemsTouchingDifferentImagesShareOneBindingLayout()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            image float4 left[16, 16];
            image float4 right[16, 16];
            block Commands next[1];

            system pick once writes next { next.set(0, 0, uint3(1, 1, 1)); next.use(1); }
            system fillLeft launched by next each i < 16 in groups of 16 writes left { left[uint2(i, 0)] = float4(1, 0, 0, 1); }
            system fillRight launched by next each i < 16 in groups of 16 writes right { right[uint2(i, 0)] = float4(0, 0, 1, 1); }

            present(left);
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
}
