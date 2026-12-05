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

    private static CompiledShader CompileXs(string source) =>
        SlangShaders.CompileEffectBody("watch", source);

    private static string Xs(string source) => ShaderStack.Compose("watch", [new StackFile("graph.xs", source)]);

    [Test]
    public void WatchingAScaledImageEmitsASharedCopy()
    {
        string source = Xs("""
            import xanadu;
            [Scale(0.5)] image float4 down;
            image float4 shown;
            system half each pixel px in down { px.value = float4(px.uv, 0, 1); }
            system show each pixel px in shown reads down { px.value = down[px.at / 2]; }
            present(shown);
            """);
        StackBuild build = CompileXs(WatchNodes.Ask(source, [], "down")).Build!.Shape;

        Assert.That(build.Images.Single(im => im.Name == WatchNodes.SharedImage).Shared, Is.True);
        Assert.That(build.Buffers.Single(b => b.Name == WatchNodes.SharedImageInfo).Shared, Is.True);
        Assert.That(build.Passes.Select(p => p.Name), Does.Contain(WatchNodes.CopyPrefix + "down"));
    }

    [Test]
    public void WatchingAWorldPartABlockPartAndAResourceCompiles()
    {
        string source = Xs("""
            import xanadu;
            component Spark { float2 at; float age; }
            query living = entity with Spark max 64;
            resource uint counted;
            block Field field[16, 16];
            system age in Sim each entity e (inout Spark s) { s.age += dt; }
            system count once reads living writes counted { counted = living.count; }
            system pour each i < 16 writes field { field.deposit(float2(i / 16.0, 0.5), 1); }
            float4 shade(ItemInput i) { return float4(field.shown(i.uv), counted, 0, 1); }
            """);
        StackBuild build = CompileXs(WatchNodes.Ask(source, ["world_rows", "field_cells", "counted"], null)).Build!.Shape;

        foreach (string watched in new[] { "world_rows", "field_cells", "counted" })
            Assert.That(build.Buffers.Single(b => b.Name == WatchNodes.OutPrefix + watched).Reported, Is.True, watched);
        string[] order = [.. build.Schedule.OfType<BuildCall>().Select(call => build.Passes[call.Pass].Name)];
        Assert.That(System.Array.IndexOf(order, WatchNodes.CopyPrefix + "field_cells"), Is.GreaterThan(System.Array.IndexOf(order, "pour")));
    }
}
