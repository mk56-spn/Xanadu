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
        SlangShaders.CompileEffectBody("watch", ShaderStack.Compose("watch", [new StackFile("graph.xs", source)]));

    [Test]
    public void UnwatchedSourceIsUnchanged()
    {
        const string source = "list float xs[8];\nsystem fill each i < 8 out xs { xs[i] = float(i); }\n";
        Assert.That(WatchNodes.Lower(source), Is.EqualTo(source));
    }

    [Test]
    public void WatchingStructListReportsAndReflectsFields()
    {
        const string source = """
            struct Dot { float2 pos; float age; uint alive; uint pad; };
            list Dot dots[16];
            system fill each i < 16 out dots { dots[i].pos = float2(i, i * 2); dots[i].age = 1.0; dots[i].alive = 1u; }
            """;
        CompiledShader compiled = Compile(WatchNodes.Request(source, ["dots"], null));
        StackBuild build = compiled.Build!.Shape;

        Assert.That(build.Buffers.Single(b => b.Name == WatchNodes.OutPrefix + "dots").Reported, Is.True);
        Assert.That(build.Passes.Select(p => p.Name), Does.Contain(WatchNodes.CopyPrefix + "dots"));
        Assert.That(build.Passes.Select(p => p.Name), Does.Contain(WatchNodes.BeforeCopyPrefix + "dots"));
        Assert.That(compiled.Build.Snapshots, Is.True);

        Assert.That(compiled.BufferLayouts.TryGetValue("dots", out BufferLayout? layout), Is.True);
        Assert.That(layout!.Stride, Is.EqualTo(20));
        (string, int, ScalarKind, int)[] expected =
        [
            ("pos", 0, ScalarKind.Float, 2),
            ("age", 8, ScalarKind.Float, 1),
            ("alive", 12, ScalarKind.Uint, 1),
        ];
        Assert.That(layout.Fields.Select(f => (f.Name, f.Offset, f.Kind, f.Columns)), Is.EqualTo(expected));
    }

    [Test]
    public void FieldsSitWhereTheShaderPacksThem()
    {
        const string source = """
            struct Part { float3 at; float3 turn; float scale; };
            struct Pair { Part parts[2]; uint on; float3x3 basis; };
            list Pair pairs[16];
            system fill each i < 16 out pairs { pairs[i].parts[1].turn = float3(i, 1, 2); pairs[i].on = i; }
            """;
        CompiledShader compiled = Compile(WatchNodes.Request(source, ["pairs"], null));

        BufferLayout layout = compiled.BufferLayouts["pairs"];
        Assert.That(layout.Stride, Is.EqualTo(96));
        Assert.That(layout.Fields.Select(f => (f.Name, f.Offset)), Is.EqualTo(new[]
        {
            ("parts[0].at", 0), ("parts[0].turn", 12), ("parts[0].scale", 24),
            ("parts[1].at", 28), ("parts[1].turn", 40), ("parts[1].scale", 52),
            ("on", 56), ("basis[0]", 60), ("basis[1]", 72), ("basis[2]", 84),
        }));
    }

    [Test]
    public void WatchingStoredValueReportsIt()
    {
        const string source = """
            struct Book { uint frame; uint count[2]; float owed; };
            resource Book book;
            system step once out book { book.frame += 1; }
            """;
        CompiledShader compiled = Compile(WatchNodes.Request(source, ["book"], null));
        StackBuild build = compiled.Build!.Shape;

        BuildBuffer reported = build.Buffers.Single(b => b.Name == WatchNodes.OutPrefix + "book");
        Assert.That((reported.Reported, reported.Count), Is.EqualTo((true, 1L)));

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
            system show each pixel px in shown in down { px.value = down[px.at / 2]; }
            present(shown);
            """);
        StackBuild build = CompileXs(WatchNodes.Request(source, [], "down")).Build!.Shape;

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
            system age of Sim each entity e (inout Spark s) { s.age += dt; }
            system count once in living out counted { counted = living.count; }
            system pour each i < 16 out field { field.deposit(float2(i / 16.0, 0.5), 1); }
            float4 shade(ItemInput i) { return float4(field.shown(i.uv), counted, 0, 1); }
            """);
        StackBuild build = CompileXs(WatchNodes.Request(source, ["world_rows", "field_cells", "counted"], null)).Build!.Shape;

        foreach (string watched in new[] { "world_rows", "field_cells", "counted" })
            Assert.That(build.Buffers.Single(b => b.Name == WatchNodes.OutPrefix + watched).Reported, Is.True, watched);
        string[] order = [.. build.Schedule.OfType<BuildCall>().Select(call => build.Passes[call.Pass].Name)];
        Assert.That(System.Array.IndexOf(order, WatchNodes.CopyPrefix + "field_cells"), Is.GreaterThan(System.Array.IndexOf(order, "pour")));
    }
}
