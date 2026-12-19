using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Shape sites: the IDE's compile marks each shape where its first run of placement ends, and the GPU reports it.</summary>
[TestFixture, Parallelizable(ParallelScope.Self)]
public sealed class ShapeSitesTests
{
    private SlangHandleTags _tags = null!;

    [OneTimeSetUp]
    public void Build()
    {
        ShippedLibrary.UseForCompiling();
        _tags = SlangHandleTags.FromSources(ShippedLibrary.Sources);
    }

    private const string Code = """
        import xanadu;
        float4 shade(Canvas canvas)
        {
            colour c = colours.navy;
            c.paint(Box(float2(80, 40)).moved(float2(40, -12)).rotated(0.5).mirrored(), colours.gold);
            c.paint(Circle(60).anchored(anchor.top).melted(Line(float2(0, 0), float2(50, 50), 4), 8).filled(), colours.white);
            return c;
        }
        """;

    [Test]
    public void EachShapeIsMarkedWhereItsFirstRunEnds()
    {
        string sited = ShapeSites.Sited(Code, _tags);

        Assert.That(sited, Does.Contain(".rotated(0.5).xanaduShapeSite(0).mirrored()"));
        Assert.That(sited, Does.Contain("Circle(60).anchored(anchor.top).xanaduShapeSite(1).melted("));
        Assert.That(sited, Does.Contain("4).xanaduShapeSite(2), 8)"));
        Assert.That(sited.Count(c => c == '\n'), Is.EqualTo(Code.Count(c => c == '\n')));
    }

    [Test]
    public void RequestingAddsAReportedPassThatCompiles()
    {
        string requested = ShapeSites.Sited(Code, _tags) + $"\nuniform float4 {ShapeSites.Canvas};\n";
        StackBuild build = SlangShaders.CompileEffectBody("sites", requested).Build!.Shape;

        Assert.That(build.Passes.Select(pass => pass.Name), Does.Contain("xanaduShapeSites_run"));
        Assert.That(build.Buffers.Single(buffer => buffer.Name == ShapeSites.List).Reported, Is.True);
    }

    [Test]
    public void UnaskedMarksCompileAway()
    {
        CompiledShader compiled = SlangShaders.CompileEffectBody("sites", ShapeSites.Sited(Code, _tags));

        Assert.That(compiled.Build, Is.Null);
    }

    [Test]
    public void AReportReadsEachSitesInstancesOnce()
    {
        // Two pixels: the first sees shape 1 twice (a loop) and shape 0; the second shape 1 again, in another panel.
        var report = new Vector4[ShapeSites.Region * 2];
        report[0] = new(3, 0, 0, 0);
        (report[1], report[2]) = (new(1, 0.5f, 2, 0), new(40, -12, 0, 0));
        (report[3], report[4]) = (new(0, 0, 1, 0), new(0, -150, 0, 0));
        (report[5], report[6]) = (new(1, 0.5f, 2, 0), new(40, -12, 0, 0));
        report[ShapeSites.Region] = new(1, 0, 0, 0);
        (report[ShapeSites.Region + 1], report[ShapeSites.Region + 2]) = (new(1, 0.5f, 2, 0), new(40, -12, 200, 100));

        var placed = ShapeSites.Read(MemoryMarshal.AsBytes(report.AsSpan()));

        Assert.That(placed, Has.Count.EqualTo(2));
        Assert.That(placed[0], Is.EqualTo(new[] { new SitedShape(new Similarity(new Vector2(0, -150), 0, 1), Vector2.Zero) }));
        Assert.That(placed[1], Is.EqualTo(new[]
        {
            new SitedShape(new Similarity(new Vector2(40, -12), 0.5f, 2), Vector2.Zero),
            new SitedShape(new Similarity(new Vector2(40, -12), 0.5f, 2), new Vector2(200, 100)),
        }));
    }

    [Test]
    public void APickTakesTheLastShapePaintedUnderThePixelElseTheNearestEdgeInReach()
    {
        int last = ShapeSites.Grid * ShapeSites.Grid * ShapeSites.Region;
        var report = new Vector4[last + ShapeSites.Region];
        report[last] = new(3, 0, 0, 0);
        (report[last + 1], report[last + 2]) = (new(0, 0, 1, -20), new(0, 0, 0, 0));
        (report[last + 3], report[last + 4]) = (new(1, 0, 1, -2), new(10, 0, 0, 0));
        (report[last + 5], report[last + 6]) = (new(2, 0, 1, 1), new(30, 0, 0, 0));

        Assert.That(ShapeSites.Picked(MemoryMarshal.AsBytes(report.AsSpan()), 4)?.Site, Is.EqualTo(1));

        report[last + 3].W = 3;
        Assert.That(ShapeSites.Picked(MemoryMarshal.AsBytes(report.AsSpan()), 4)?.Site, Is.EqualTo(0));

        report[last + 1].W = 6;
        Assert.That(ShapeSites.Picked(MemoryMarshal.AsBytes(report.AsSpan()), 4)?.Site, Is.EqualTo(2));
        Assert.That(ShapeSites.Picked(MemoryMarshal.AsBytes(report.AsSpan()), 0.5f), Is.Null);
    }

    [Test]
    public void UnderListsTheInsideShapesTopFirstThenTheNearEdges()
    {
        int last = ShapeSites.Grid * ShapeSites.Grid * ShapeSites.Region;
        var report = new Vector4[last + ShapeSites.Region];
        report[last] = new(4, 0, 0, 0);
        (report[last + 1], report[last + 2]) = (new(0, 0, 1, -20), new(0, 0, 0, 0));
        (report[last + 3], report[last + 4]) = (new(1, 0, 1, 3), new(10, 0, 0, 0));
        (report[last + 5], report[last + 6]) = (new(2, 0, 1, -1), new(30, 0, 0, 0));
        (report[last + 7], report[last + 8]) = (new(3, 0, 1, 1), new(50, 0, 0, 0));

        var under = ShapeSites.Under(MemoryMarshal.AsBytes(report.AsSpan()), 4);

        Assert.That(under.Select(one => one.Site), Is.EqualTo(new[] { 2, 0, 3, 1 }));
    }
}
