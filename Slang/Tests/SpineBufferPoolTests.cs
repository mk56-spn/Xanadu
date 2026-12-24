using NUnit.Framework;
using Xanadu.Slang.Spine;
using XSlang;

namespace Xanadu.Slang.Tests;

/// <summary><c>pool Buffer</c>: a kept storage buffer reached by its name, sized by rows, optionally backed by a data file.</summary>
[TestFixture]
public sealed class SpineBufferPoolTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void APoolBufferIsReadAndWrittenByNameAndCarriesItsFile()
    {
        const string src = """
            const uint Points = 256u;
            struct Point { float2 at; float heat; uint hits; };

            pool Buffer points[2] { type: Point, rows: Points, file: "tests/points" };
            pool Buffer scratch[1] { type: float, rows: 64 };

            void Frame() { Warm(); }
            [Threads(Points)] void Warm(uint i)
            {
                Point p = points[i];
                p.heat += 0.1;
                points[i] = p;
                InterlockedAdd(points.slot(1)[i].hits, 1u);
                scratch[i % scratch.rows] = p.heat * float(points.count);
            }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("points.xs", src)]);

        Assert.That(plan.Buffers, Has.Count.EqualTo(2));
        SpineBufferSlot points = plan.Buffers[0];
        Assert.That(points.Name, Is.EqualTo("points"));
        Assert.That(points.Type, Is.EqualTo("Point"));
        Assert.That(points.Stride, Is.EqualTo(16));
        Assert.That((points.Count, points.Rows), Is.EqualTo((2, 256)));
        Assert.That(points.File, Is.EqualTo("tests/points"));
        Assert.That(points.Bytes, Is.EqualTo(16L * 2 * 256));
        Assert.That(plan.Buffers[1].File, Is.Null);
        Assert.That(plan.Buffers[1].Stride, Is.EqualTo(4));
        Assert.That(plan.Buffers[0].BdaSlot, Is.Not.EqualTo(plan.Buffers[1].BdaSlot));
    }

    [Test]
    public void APoolBufferWithoutRowsOrWithASurfaceOptionIsAnError()
    {
        Assert.That(() => SpineBackend.CompileFrames([("a.xs", "pool Buffer a[1] { type: float };\nvoid Frame() { }")]),
            Throws.InstanceOf<XsError>().With.Message.Contains("rows"));
        Assert.That(() => SpineBackend.CompileFrames([("b.xs", "pool Buffer b[1] { type: float, rows: 4, history: true };\nvoid Frame() { }")]),
            Throws.InstanceOf<XsError>().With.Message.Contains("history"));
    }

    [Test]
    public void AOneSlotPoolBufferOmitsCountAndIndexesDirectly()
    {
        const string src = """
            const uint Points = 64u;
            struct Point { float heat; uint hits; };

            pool Buffer chart { type: Point, rows: Points };

            void Frame() { Warm(); }
            [Threads(Points)] void Warm(uint i)
            {
                chart[i].heat += 0.1;
                InterlockedAdd(chart[i].hits, 1u);
                Point* p = chart;
                p[i % chart.rows].heat += float(chart.count);
            }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("chart.xs", src)], watch: true);
        Assert.That(plan.Buffers, Has.Count.EqualTo(1));
        Assert.That((plan.Buffers[0].Name, plan.Buffers[0].Count, plan.Buffers[0].Rows), Is.EqualTo(("chart", 1, 64)));
    }
}
