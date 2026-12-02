using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Watch lowering and buffer layout reflection: watching a list, stored value, bundle or image compiles cleanly.</summary>
[TestFixture]
public sealed class WatchNodeTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("watch", ShaderStack.Compose("watch", [new StackFile("graph.slang", source)]));

    [Test]
    public void UnwatchedSourceIsUnchanged()
    {
        const string source = "[Size(8)] List<float> xs;\n[Pass(over: 8)] void fill(uint i) { xs[i] = float(i); }\nvoid graph() { fill(); }\n";
        Assert.That(WatchNodes.Lower(source), Is.EqualTo(source));
    }

    [Test]
    public void WatchingStructListReportsAndReflectsFields()
    {
        const string source = """
            struct Dot { float2 pos; float age; uint alive; uint pad; };
            [Size(16)] List<Dot> dots;
            [Pass(over: 16)] void fill(uint i) { dots[i].pos = float2(i, i * 2); dots[i].age = 1.0; dots[i].alive = 1u; }
            void graph() { fill(); }
            """;
        CompiledShader compiled = Compile(WatchNodes.Ask(source, ["dots"], null));
        StackBuild build = compiled.Build!.Shape;

        Assert.That(build.Buffers.Single(b => b.Name == WatchNodes.OutPrefix + "dots").Reported, Is.True);
        Assert.That(build.Passes.Select(p => p.Name), Does.Contain(WatchNodes.CopyPrefix + "dots"));
        Assert.That(build.Passes.Select(p => p.Name), Does.Contain(WatchNodes.BeforeCopyPrefix + "dots"));
        Assert.That(compiled.Build.Snapshots, Is.True);

        Assert.That(compiled.BufferLayouts.TryGetValue("dots", out BufferLayout? layout), Is.True);
        Assert.That(layout!.Stride, Is.EqualTo(24));
        (string, int, ScalarKind, int)[] expected =
        [
            ("pos", 0, ScalarKind.Float, 2),
            ("age", 8, ScalarKind.Float, 1),
            ("alive", 12, ScalarKind.Uint, 1),
        ];
        Assert.That(layout.Fields.Select(f => (f.Name, f.Offset, f.Kind, f.Columns)), Is.EqualTo(expected));
    }

    [Test]
    public void WatchingStoredValueReportsIt()
    {
        const string source = """
            struct Book { uint frame; uint count[2]; float owed; };
            Stored<Book> book;
            [Pass(1, over: 1)] void step(uint i) { book.frame += 1; }
            void graph() { step(); }
            """;
        CompiledShader compiled = Compile(WatchNodes.Ask(source, ["book"], null));
        StackBuild build = compiled.Build!.Shape;

        BuildBuffer reported = build.Buffers.Single(b => b.Name == WatchNodes.OutPrefix + "book");
        Assert.That(reported.Reported, Is.True);
        Assert.That(reported.Stored, Is.True);

        Assert.That(compiled.BufferLayouts.TryGetValue("book", out BufferLayout? layout), Is.True);
        Assert.That(layout!.Fields.Select(f => f.Name), Is.EqualTo((string[])["frame", "count[0]", "count[1]", "owed"]));
    }

    [Test]
    public void WatchingScaledImageEmitsSharedCopy()
    {
        string folder = Path.Combine(Path.GetDirectoryName(ShippedLibrary.Path)!, "Lab/dual_kawase");
        string source = WatchNodes.Ask(ShaderStack.Compose(folder, ShaderStack.Read(folder)), [], "down1");
        CompiledShader compiled = SlangShaders.CompileEffectBody("dual_kawase", source);
        StackBuild build = compiled.Build!.Shape;

        Assert.That(build.Images.Single(im => im.Name == WatchNodes.SharedImage).Shared, Is.True);
        Assert.That(build.Buffers.Single(b => b.Name == WatchNodes.SharedImageInfo).Shared, Is.True);
        Assert.That(build.Passes.Select(p => p.Name), Does.Contain(WatchNodes.CopyPrefix + "down1"));
    }

    [Test]
    public void WatchingParticlesWorldAndBookCompiles()
    {
        string folder = Path.Combine(Path.GetDirectoryName(ShippedLibrary.Path)!, "Lab/particles");
        string source = WatchNodes.Ask(ShaderStack.Compose(folder, ShaderStack.Read(folder)), ["world_particles_Particle", "book"], null);
        CompiledShader compiled = SlangShaders.CompileEffectBody("particles", source);
        StackBuild build = compiled.Build!.Shape;

        Assert.That(build.Buffers.Single(b => b.Name == WatchNodes.OutPrefix + "world_particles_Particle").Reported, Is.True);
        Assert.That(build.Buffers.Single(b => b.Name == WatchNodes.OutPrefix + "book").Reported, Is.True);
        Assert.That(compiled.BufferLayouts.TryGetValue("world_particles_Particle", out BufferLayout? layout), Is.True);
        Assert.That(layout!.Fields.Select(f => f.Name), Does.Contain("position").And.Contain("velocity").And.Contain("emitter"));
    }

    [Test]
    public void EditorDataViewShadersCompile()
    {
        string root = Path.GetDirectoryName(ShippedLibrary.Path)!;
        foreach (string stack in new[] { "Editor/image_view", "Editor/data_plot" })
        {
            string folder = Path.Combine(root, stack);
            CompiledShader compiled = SlangShaders.CompileEffectBody(stack, ShaderStack.Compose(folder, ShaderStack.Read(folder)));
            Assert.That(compiled.Build, Is.Not.Null, stack);
        }
    }
}
