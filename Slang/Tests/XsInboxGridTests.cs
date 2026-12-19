using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>XSlang's <c>inbox</c> (rows the host hands in), a draw's <c>raster grid(c, r) of f</c> and <c>present(shown, depth)</c> and <c>outbox</c>, through the compile.</summary>
[TestFixture]
public sealed class XsInboxGridTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("xs", ShaderStack.Compose("xs", [new StackFile("graph.xs", source)]));

    private const string Notes = """
        import xanadu;

        struct Shown { float2 at; float4 colour; };
        inbox Shown looks[8];
        [Default(0)] uniform int lookCount;

        system placed each n < lookCount in looks
        {
            ItemVertex corner(uint k)
            {
                ItemVertex v = item.corner(k);
                v.position += looks[n].at;
                return v;
            }
            raster grid(3, 2) of corner

            each fragment ItemInput f
            {
                merge looks[n].colour into frame;
            }
        }
        """;

    [Test]
    public void AnInboxIsAHostBufferOfItsRows()
    {
        BuildBuffer looks = Compile(Notes).Build!.Shape.Buffers.Single(buffer => buffer.Name == "looks");
        Assert.That((looks.Host, looks.Count, looks.Type), Is.EqualTo((true, 8L, "Shown")));
    }

    [Test]
    public void AnUnsizedInboxIsSizedByTheHost() =>
        Assert.That(Compile(Notes.Replace("looks[8];", "looks;")).Build!.Shape.Buffers.Single(buffer => buffer.Name == "looks").HostSized);

    [Test]
    public void ASystemWritingAnInboxIsRefused() =>
        Assert.That(() => Compile(Notes.Replace("in looks", "out looks")),
            Throws.InvalidOperationException.With.Message.Contains("looks is an inbox"));

    [Test]
    public void AGridRasterDrawsItsCells()
    {
        BuildPass placed = Compile(Notes).Build!.Shape.Passes.Single();
        Assert.That((placed.Draw!.Value.Across, placed.Draw!.Value.Down), Is.EqualTo((3, 2)));
    }

    [Test]
    public void AGridOfNoCellsIsRefused() =>
        Assert.That(() => Compile(Notes.Replace("grid(3, 2)", "grid(0, 2)")),
            Throws.InvalidOperationException.With.Message.Contains("cells a side"));

    private const string Sea = """
        import xanadu;

        image float4 shown;
        image float depth;

        system sea each pixel px in shown out depth
        {
            depth[px.at] = px.centred.y;
            px.value = float4(1);
        }

        present(shown, depth);
        """;

    [Test]
    public void APresentWithADepthWritesIt()
    {
        BuildPass present = Compile(Sea).Build!.Shape.Passes.Single(pass => pass.Name == "present_shown_depth");
        Assert.That(present.DepthField, Is.EqualTo("far"));
    }

    [Test]
    public void APresentOfADepthThatIsntOneIsRefused() =>
        Assert.That(() => Compile(Sea.Replace("present(shown, depth)", "present(shown, shown)")),
            Throws.InvalidOperationException.With.Message.Contains("a float image's depth"));

    [Test]
    public void AnOutboxIsReportedToTheHost()
    {
        string source = Sea.Replace("image float depth;", "image float depth;\noutbox uint seen[4];")
            .Replace("writes depth", "writes depth, seen").Replace("px.value = float4(1);", "px.value = float4(1); seen[0] = 1;");
        BuildBuffer seen = Compile(source).Build!.Shape.Buffers.Single(buffer => buffer.Name == "seen");
        Assert.That((seen.Reported, seen.Count), Is.EqualTo((true, 4L)));
    }

    [Test]
    public void AnOutboxWithEmptyBracketsIsSizedByTheHost()
    {
        string source = Sea.Replace("image float depth;", "image float depth;\noutbox uint seen[];")
            .Replace("writes depth", "writes depth, seen").Replace("px.value = float4(1);", "px.value = float4(1); seen[0] = 1;");
        BuildBuffer seen = Compile(source).Build!.Shape.Buffers.Single(buffer => buffer.Name == "seen");
        Assert.That((seen.Reported, seen.HostSized, seen.Stored), Is.EqualTo((true, true, false)));
    }

    [Test]
    public void AListWithEmptyBracketsIsSizedByTheHost()
    {
        string source = Sea.Replace("image float depth;", "image float depth;\nlist uint seen[];")
            .Replace("writes depth", "writes depth, seen").Replace("px.value = float4(1);", "px.value = float4(1); seen[0] = 1;");
        BuildBuffer seen = Compile(source).Build!.Shape.Buffers.Single(buffer => buffer.Name == "seen");
        Assert.That((seen.Reported, seen.HostSized, seen.Host), Is.EqualTo((false, true, false)));
    }

    [Test]
    public void AnXSlangStackKeepsItsRangesInAnOutbox()
    {
        string ranged = Sea.Replace("px.value = float4(1);", "px.value = float4(1); xanaduRangeAdd(0, px.centred.x);");
        StackBuild plan = Compile(ranged).Build!.Shape;
        Assert.That(plan.Buffers.Single(buffer => buffer.Name == FrameRanges.List).Reported);
        Assert.That(plan.Passes.Select(pass => pass.Name), Does.Contain("xanaduRangesRoll"));
    }

    [Test]
    public void APrintInASystemClearsItsRingFirst()
    {
        string printed = Sea.Replace("import xanadu;", "import xanadu;\nimport debug;")
            .Replace("px.value = float4(1);", "px.value = float4(1); print(\"x {}\", px.centred.x);");
        StackBuild plan = SlangShaders.CompileEffectBody("xs", DebugNodes.Request(ShaderStack.Compose("xs", [new StackFile("graph.xs", printed)]))).Build!.Shape;
        Assert.That(plan.Buffers.Single(buffer => buffer.Name == DebugNodes.Ring).Reported);
        BuildStep first = plan.Schedule.First();
        Assert.That(plan.Passes[((BuildCall)first).Pass].Name, Is.EqualTo("xanaduPrintsClear"));
    }

    [Test]
    public void SharedDeclarationsAreTheFrames()
    {
        string shared = Sea.Replace("image float depth;", "[Shared] image float depth;\n[Shared] list float4 spots[8];")
            .Replace("writes depth", "writes depth, spots").Replace("px.value = float4(1);", "px.value = float4(1); spots[0] = 1;");
        StackBuild plan = Compile(shared).Build!.Shape;
        Assert.That(plan.Images.Single(image => image.Name == "depth").Shared);
        Assert.That(plan.Buffers.Single(buffer => buffer.Name == "spots").Shared);
    }

    [Test]
    public void APixelSystemRunsOverItsImagesSize()
    {
        string halved = Sea.Replace("image float depth;", "image float depth;\n[Scale(0.5)] image float4 bloom;\nimage float4 held[64, 32];")
            .Replace("present(shown, depth);", "present(shown, depth);\nsystem half each pixel b in bloom { b.value = float4(1); }\nsystem fixed each pixel h in held { h.value = float4(1); }");
        StackBuild plan = Compile(halved).Build!.Shape;
        Assert.That(plan.Images.Single(image => image.Name == "bloom").Size.Scale, Is.EqualTo(0.5f));
        Assert.That((plan.Images.Single(image => image.Name == "held").Size.Width, plan.Images.Single(image => image.Name == "held").Size.Height), Is.EqualTo((64, 32)));
        Assert.That(plan.Passes.Single(pass => pass.Name == "half").PixelsOver, Is.EqualTo("bloom"));
        Assert.That(plan.Passes.Single(pass => pass.Name == "sea").PixelsOver, Is.Null);
    }
}
