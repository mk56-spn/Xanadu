using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Stage K2's handle kinds: angles, widths and reaches, on constructors and on steps, read with the shipped library.</summary>
[TestFixture, Parallelizable(ParallelScope.Self)]
public sealed class SlangStepHandlesTests
{
    private static readonly Vector2 Canvas = new(400, 300);
    private SlangCompletions _completions = null!;
    private SlangHandleTags _tags = null!;

    /// <summary>
    /// Every constructor parameter of every <c>IShape</c> in <c>prims.slang</c> is tagged now; this stays empty so any new
    /// shape must tag its parameters too.
    /// </summary>
    private static readonly Dictionary<string, string[]> Untagged = [];

    [OneTimeSetUp]
    public void Build()
    {
        _completions = SlangCompletions.FromSources(ShippedLibrary.Sources, ShaderConstants.FromSources(ShippedLibrary.Sources), []);
        _tags = SlangHandleTags.FromSources(ShippedLibrary.Sources);
    }

    private ShapeChain Find(string code) => SlangShapeChains.Find(code, _tags, _ => null)[0];

    private ChainHandles Handles(ShapeChain chain) => SlangHandles.Of(chain, _tags, _completions.ParameterNames, Canvas)!;

    private string Drag(string code, Func<ChainHandle, bool> which, Vector2 by)
    {
        ShapeChain chain = Find(code);
        ChainHandles handles = Handles(chain);
        ChainHandle handle = handles.Handles.Single(which);
        SlangHandleDrag drag = SlangHandleDrag.Take(handles, handle, handle.At, _completions.ParameterNames);
        HandleEdit edit = drag.Edit(chain, drag.Pull(handle.At + by, Canvas), _completions.ParameterNames)!.Value;
        return code[..edit.From] + edit.Text + code[edit.To..];
    }

    [Test]
    public void EveryPrimsParametersAreTaggedOrListedAsWaiting()
    {
        List<string> missing = [];
        string prims = ShippedLibrary.Sources.Single(source => source.Contains("public struct Circle : IShape"));
        foreach (string shape in prims.Split('\n')
                     .Select(line => System.Text.RegularExpressions.Regex.Match(line, @"^public struct (\w+) : IShape\b"))
                     .Where(match => match.Success).Select(match => match.Groups[1].Value).Distinct())
        {
            HashSet<string> tagged = [.. _tags.Of(shape).Select(tag => tag.Parameter)];
            string[] waiting = Untagged.GetValueOrDefault(shape) ?? [];
            for (int index = 0; _completions.ParameterNames(shape, index) is { Count: > 0 } names; index++)
            {
                foreach (string name in names.Where(name => !tagged.Contains(name) && !waiting.Contains(name)))
                    missing.Add($"{shape}.{name}");
            }

            foreach (string name in waiting.Where(tagged.Contains))
                missing.Add($"{shape}.{name} is tagged now: take it off the waiting list");
        }

        Assert.That(missing, Is.Empty);
    }

    [Test]
    public void AnArcsGapIsADotRoundFromTheBottom()
    {
        ChainHandle gap = Handles(Find("Arc(50, 6, 0.5)")).Handles.Single(handle => handle.Kind == HandleKind.Angle);
        Assert.That(Vector2.Distance(gap.At, new Vector2(MathF.Sin(0.5f), MathF.Cos(0.5f)) * 50), Is.LessThan(1e-3f));
        // Round to straight right of the centre: a quarter turn from the bottom.
        Assert.That(Drag("Arc(50, 6, 0.5)", handle => handle.Kind == HandleKind.Angle, new Vector2(50, 0) - gap.At), Is.EqualTo("Arc(50, 6, 1.57)"));
    }

    [Test]
    public void AGapNotWrittenYetIsAdded() =>
        Assert.That(Drag("Arc(50, 6)", handle => handle.Kind == HandleKind.Angle, new Vector2(-50, -50)), Is.EqualTo("Arc(50, 6, 1.57)"));

    [Test]
    public void APiesAngleOpensFromTheTop()
    {
        ChainHandle angle = Handles(Find("Pie(40, 1)")).Handles.Single(handle => handle.Kind == HandleKind.Angle);
        Assert.That(Vector2.Distance(angle.At, new Vector2(MathF.Sin(1), -MathF.Cos(1)) * 40), Is.LessThan(1e-3f));
    }

    [Test]
    public void AnArcsThicknessIsABandOnItsRing() =>
        Assert.That(Drag("Arc(50, 6)", handle => handle.Kind == HandleKind.Width, new Vector2(2, 0)), Is.EqualTo("Arc(50, 10)"));

    [Test]
    public void AStrokesWidthSitsOutFromTheEdgeAndDragsInPlacedUnits()
    {
        const string Code = "Circle(40).moved(float2(10, 0)).scaled(2).stroked(3)";
        ChainHandle width = Handles(Find(Code)).Handles.Single(handle => handle.Kind == HandleKind.Width);
        Assert.That(width.Step, Is.EqualTo(2));
        Assert.That(width.Key, Is.EqualTo("2.width"));
        Assert.That(width.At, Is.EqualTo(new Vector2(10 + 80 + 1.5f, 0)));
        Assert.That(Drag(Code, handle => handle.Kind == HandleKind.Width, new Vector2(1.5f, 0)), Is.EqualTo("Circle(40).moved(float2(10, 0)).scaled(2).stroked(6)"));
    }

    [Test]
    public void AStepsOwnValueIsFoundPastAPosition()
    {
        const string Code = "Box(float2(60, 40)).hollowed(4).stroked(p, 2.5)";
        ChainHandles handles = Handles(Find(Code));
        Assert.That(handles.Handles.Where(handle => handle.Step >= 0).Select(handle => (handle.Kind, handle.Parameter)),
            Is.EqualTo(new[] { (HandleKind.Reach, "thickness"), (HandleKind.Width, "width") }));
        Assert.That(Drag(Code, handle => handle.Kind == HandleKind.Reach, new Vector2(3.2f, 0)), Is.EqualTo("Box(float2(60, 40)).hollowed(7).stroked(p, 2.5)"));
        Assert.That(Drag(Code, handle => handle.Kind == HandleKind.Width, new Vector2(0.4f, 0)), Is.EqualTo("Box(float2(60, 40)).hollowed(4).stroked(p, 3.5)"));
    }

    [Test]
    public void AWorkedOutStepValueHasNoHandle() =>
        Assert.That(Handles(Find("Circle(40).stroked(2 + pulse)")).Handles.Where(handle => handle.Step >= 0), Is.Empty);

    [Test]
    public void ADragsCompileLiftsStepValuesAndAMissingGap()
    {
        const string Code = """
            import xanadu;
            float4 shade(Canvas canvas)
            {
                colour c = colours.navy;
                c.paint(Arc(50, 6).hollowed(2), colours.gold);
                c.paint(Circle(30).stroked(3), colours.white);
                return c;
            }
            """;
        SlangDragLift lift = SlangDragLift.Of(Code, _tags, _completions.ParameterNames, _ => null);
        Assert.That(lift.Values.Where(value => value.Chain == 0).Select(value => value.Parameter),
            Is.EquivalentTo(new[] { "radius", "thickness", "gap", "0.thickness", "moved", "rotated", "scaled" }));
        Assert.That(lift.Values.Single(value => value.Chain == 1 && value.Parameter == "0.width").Value, Is.EqualTo(new[] { 3f }));
        ShippedLibrary.UseForCompiling();
        Assert.DoesNotThrow(() => SlangShaders.CompileEffectBody("lifted", lift.Text));
    }

    [Test]
    public void AStarsSharpnessIsADotUpItsArm()
    {
        ChainHandle sharp = Handles(Find("Star(5, 50, 0.6)")).Handles.Single(handle => handle.Kind == HandleKind.Ratio);
        Assert.That(Vector2.Distance(sharp.At, new Vector2(0, -30)), Is.LessThan(1e-3f));
        Assert.That(Drag("Star(5, 50, 0.6)", handle => handle.Kind == HandleKind.Ratio, new Vector2(0, -10)), Is.EqualTo("Star(5, 50, 0.8)"));
        Assert.That(Handles(Find("Star(5, 50)")).Handles.Where(handle => handle.Kind == HandleKind.Ratio), Is.Empty,
            "an unwritten ratio's default isn't 0, so it has no dot to start from");
    }

    [Test]
    public void SpansSizeAShapeAndDragFromTheirHalf()
    {
        ChainHandles spike = Handles(Find("Spike(70, 80)"));
        Assert.That(spike.HasExtent && spike.Extent == new Vector2(35, 40), Is.True);
        Assert.That(spike.Handles.Where(handle => handle.Kind == HandleKind.Span).Select(handle => handle.At),
            Is.EqualTo(new[] { new Vector2(35, 0), new Vector2(0, 40) }));
        Assert.That(Drag("Spike(70, 80)", handle => handle is { Kind: HandleKind.Span, Parameter: "height" }, new Vector2(0, 5)), Is.EqualTo("Spike(70, 90)"));
        Assert.That(Handles(Find("Heart(80)")).Extent, Is.EqualTo(new Vector2(40, 40)), "a span one way sizes both");
    }

    [Test]
    public void AMoonsBiteOffsetIsADotOnItsCentre() =>
        Assert.That(Drag("Moon(50, 40, 30)", handle => handle.Kind == HandleKind.Offset, new Vector2(-12, 4)), Is.EqualTo("Moon(50, 40, 18)"));

    [Test]
    public void ACrossIsSizedAndItsRadiusGrowsIt()
    {
        ChainHandle radius = Handles(Find("Cross(float2(100, 30), 4)")).Handles.Single(handle => handle.Kind == HandleKind.Reach);
        Assert.That(radius.At, Is.EqualTo(new Vector2(54, 0)));
    }

    [Test]
    public void RepeatedsRingSitsOnTheFirstCopyInItsOwnSpace()
    {
        const string Code = "Circle(10).moved(float2(5, 0)).repeated(4, 60).moved(float2(100, 0))";
        ChainHandle ring = Handles(Find(Code)).Handles.Single(handle => handle.Kind == HandleKind.Ring);
        Vector2 first = new Vector2(MathF.Cos(MathF.PI / 4), MathF.Sin(MathF.PI / 4)) * 60;
        Assert.That(Vector2.Distance(ring.At, new Vector2(100, 0) + first), Is.LessThan(1e-3f), "the move before it is the circle's, inside the copies");
        Assert.That(Drag(Code, handle => handle.Kind == HandleKind.Ring, Vector2.Normalize(first) * 20), Is.EqualTo(Code.Replace("60", "80")));
    }

    [Test]
    public void TiledsSpacingIsTheNextCopyOver()
    {
        const string Code = "Box(float2(20), 3).tiled(32, float2(1, 1)).scaled(2)";
        ChainHandle spacing = Handles(Find(Code)).Handles.Single(handle => handle.Kind == HandleKind.Spacing);
        Assert.That(spacing.At, Is.EqualTo(new Vector2(64, 64)));
        Assert.That(Drag(Code, handle => handle.Kind == HandleKind.Spacing, new Vector2(16, 16)), Is.EqualTo(Code.Replace("32", "40")));
        Assert.That(Drag("Circle(5).tiled(float2(30, 20))", handle => handle.Kind == HandleKind.Spacing, new Vector2(10, -4)),
            Is.EqualTo("Circle(5).tiled(float2(40, 16))"));
    }

    [Test]
    public void CountsStepByOneAndStopAtTheirLeast()
    {
        const string Code = "Polygon(3, 45).repeated(8, 60)";
        List<ShapeCount> counts = SlangShapeCounts.Of(Find(Code), _tags, _completions.ParameterNames);
        Assert.That(counts.Select(count => (count.Label, count.Value)), Is.EqualTo(new[] { ("SIDES", 3), ("REPEATED COUNT", 8) }));
        Assert.That(counts[0].By(-1), Is.Null, "a polygon has three sides at least");
        HandleEdit more = counts[0].By(1)!.Value;
        Assert.That(Code[..more.From] + more.Text + Code[more.To..], Is.EqualTo("Polygon(4, 45).repeated(8, 60)"));
        HandleEdit fewer = counts[1].By(-1)!.Value;
        Assert.That(Code[..fewer.From] + fewer.Text + Code[fewer.To..], Is.EqualTo("Polygon(3, 45).repeated(7, 60)"));
        Assert.That(SlangShapeCounts.Of(Find("Star(n, 50)"), _tags, _completions.ParameterNames), Is.Empty);
    }

    [Test]
    public void LineTaperedLineAndArchWidthsSitPerpendicularToTheLine()
    {
        // Horizontal line from (-40, 0) to (40, 0): perp is (0, 1) (down).
        ChainHandle lineWidth = Handles(Find("Line(float2(-40, 0), float2(40, 0), 8)")).Handles.Single(h => h.Kind == HandleKind.Width);
        Assert.That(Vector2.Distance(lineWidth.At, new Vector2(0, 4)), Is.LessThan(1e-3f));
        Assert.That(Drag("Line(float2(-40, 0), float2(40, 0), 8)", h => h.Kind == HandleKind.Width, new Vector2(0, 3)),
            Is.EqualTo("Line(float2(-40, 0), float2(40, 0), 14)"));
        // Omitted width on Line starts at 0 and appends on drag.
        Assert.That(Drag("Line(float2(-40, 0), float2(40, 0))", h => h.Kind == HandleKind.Width, new Vector2(0, 5)),
            Is.EqualTo("Line(float2(-40, 0), float2(40, 0), 10)"));

        // TaperedLine has widthA at a and widthB at b.
        const string Tapered = "TaperedLine(float2(-40, 0), float2(40, 0), 10, 4)";
        ChainHandle widthA = Handles(Find(Tapered)).Handles.Single(h => h.Parameter == "widthA");
        ChainHandle widthB = Handles(Find(Tapered)).Handles.Single(h => h.Parameter == "widthB");
        Assert.That(Vector2.Distance(widthA.At, new Vector2(-40, 5)), Is.LessThan(1e-3f));
        Assert.That(Vector2.Distance(widthB.At, new Vector2(40, 2)), Is.LessThan(1e-3f));
        Assert.That(Drag(Tapered, h => h.Parameter == "widthA", new Vector2(0, 2)),
            Is.EqualTo("TaperedLine(float2(-40, 0), float2(40, 0), 14, 4)"));

        // Arch midpoint at t=0.5: 0.25*(-40,0) + 0.5*(0,-40) + 0.25*(40,0) = (0, -20), perp = (0, 1).
        const string ArchCode = "Arch(float2(-40, 0), float2(0, -40), float2(40, 0), 6)";
        ChainHandle archWidth = Handles(Find(ArchCode)).Handles.Single(h => h.Kind == HandleKind.Width);
        Assert.That(Vector2.Distance(archWidth.At, new Vector2(0, -17)), Is.LessThan(1e-3f));
        Assert.That(Drag(ArchCode, h => h.Kind == HandleKind.Width, new Vector2(0, 2)),
            Is.EqualTo("Arch(float2(-40, 0), float2(0, -40), float2(40, 0), 10)"));
    }

    [Test]
    public void CornerBoxHasFourCornerHandlesAndLiftsAsFloat4()
    {
        const string Code = "CornerBox(float2(100, 80), float4(4, 8, 12, 16))";
        List<ChainHandle> corners = [.. Handles(Find(Code)).Handles.Where(h => h.Kind == HandleKind.Corner)];
        Assert.That(corners.Count, Is.EqualTo(4));
        Assert.That(corners[0].At, Is.EqualTo(new Vector2(46, 40)));
        Assert.That(corners[1].At, Is.EqualTo(new Vector2(42, -40)));
        Assert.That(corners[2].At, Is.EqualTo(new Vector2(-38, 40)));
        Assert.That(corners[3].At, Is.EqualTo(new Vector2(-34, -40)));
        Assert.That(Drag(Code, h => h is { Kind: HandleKind.Corner, Axis: 1 }, new Vector2(-6, 0)),
            Is.EqualTo("CornerBox(float2(100, 80), float4(4, 14, 12, 16))"));
        Assert.That(Drag(Code, h => h is { Kind: HandleKind.Corner, Axis: 3 }, new Vector2(4, 0)),
            Is.EqualTo("CornerBox(float2(100, 80), float4(4, 8, 12, 20))"));

        const string Shader = """
            import xanadu;
            float4 shade(Canvas canvas)
            {
                colour c = colours.navy;
                c.paint(CornerBox(float2(100, 80), float4(4, 8, 12, 16)), colours.gold);
                return c;
            }
            """;
        SlangDragLift lift = SlangDragLift.Of(Shader, _tags, _completions.ParameterNames, _ => null);
        Assert.That(lift.Text, Does.Contain("uniform float4 "));
        ShippedLibrary.UseForCompiling();
        Assert.DoesNotThrow(() => SlangShaders.CompileEffectBody("cornerbox-lifted", lift.Text));
    }

    [Test]
    public void TrapezoidParallelogramMoonVesicaSaltireSquircleAndEggDrag()
    {
        // Trapezoid bottom/top sit on the bottom and top edges.
        ChainHandles trap = Handles(Find("Trapezoid(100, 60, 80)"));
        Assert.That(trap.Handles.Single(h => h.Parameter == "bottom").At, Is.EqualTo(new Vector2(50, 40)));
        Assert.That(trap.Handles.Single(h => h.Parameter == "top").At, Is.EqualTo(new Vector2(30, -40)));
        Assert.That(Drag("Trapezoid(100, 60, 80)", h => h.Parameter == "top", new Vector2(10, 0)), Is.EqualTo("Trapezoid(100, 80, 80)"));

        // Parallelogram skew sits on the top edge.
        ChainHandle skew = Handles(Find("Parallelogram(100, 60, 15)")).Handles.Single(h => h.Parameter == "skew");
        Assert.That(skew.At, Is.EqualTo(new Vector2(15, -30)));
        Assert.That(Drag("Parallelogram(100, 60, 15)", h => h.Parameter == "skew", new Vector2(5, 0)), Is.EqualTo("Parallelogram(100, 60, 20)"));

        // Moon bite and Vesica radius are centred on offset.
        ChainHandle bite = Handles(Find("Moon(50, 40, 30)")).Handles.Single(h => h.Parameter == "bite");
        Assert.That(bite.At, Is.EqualTo(new Vector2(30, -40)));
        Assert.That(Drag("Moon(50, 40, 30)", h => h.Parameter == "bite", new Vector2(0, -10)), Is.EqualTo("Moon(50, 50, 30)"));
        Assert.That(Drag("Vesica(50, 30)", h => h.Parameter == "radius", new Vector2(0, -10)), Is.EqualTo("Vesica(60, 30)"));

        // Saltire size + thickness.
        Assert.That(Drag("Saltire(80, 10)", h => h.Parameter == "thickness", new Vector2(3, 0)), Is.EqualTo("Saltire(80, 16)"));

        // Squircle power uses ranged ratio (1..12).
        Assert.That(Drag("Squircle(float2(100, 110), 4)", h => h.Parameter == "power", new Vector2(0, -10)), Is.EqualTo("Squircle(float2(100, 110), 6.0)"));

        // Egg tip uses corner rounding.
        Assert.That(Drag("Egg(50, 10)", h => h.Parameter == "tip", new Vector2(-5, 0)), Is.EqualTo("Egg(50, 15)"));
    }

    [Test]
    public void JoinBlendElongatedShrunkSoftAndOutlinePointsDrag()
    {
        // Blend on melted.
        const string Melted = "Circle(40).melted(Circle(30).moved(float2(50, 0)), 12)";
        ChainHandle blend = Handles(Find(Melted)).Handles.Single(h => h.Kind == HandleKind.Blend);
        Assert.That(blend.At, Is.EqualTo(new Vector2(52, 0)));
        Assert.That(Drag(Melted, h => h.Kind == HandleKind.Blend, new Vector2(8, 0)),
            Is.EqualTo("Circle(40).melted(Circle(30).moved(float2(50, 0)), 20)"));

        // Elongated in its step's space.
        const string Elongated = "Circle(20).elongated(float2(40, 20))";
        ChainHandle stretch = Handles(Find(Elongated)).Handles.Single(h => h is { Step: >= 0, Kind: HandleKind.Size });
        Assert.That(stretch.At, Is.EqualTo(new Vector2(40, 30)));
        Assert.That(Drag(Elongated, h => h is { Step: >= 0, Kind: HandleKind.Size }, new Vector2(10, 5)),
            Is.EqualTo("Circle(20).elongated(float2(60, 30))"));

        // Shrunk drags inward from the right edge.
        Assert.That(Drag("Circle(40).shrunk(6)", h => h.Kind == HandleKind.Reach, new Vector2(-4, 0)),
            Is.EqualTo("Circle(40).shrunk(10)"));

        // Soft on stroked past a position argument doesn't collide with width.
        const string Stroked = "Circle(40).stroked(p, 3, 2)";
        ChainHandles stroked = Handles(Find(Stroked));
        Assert.That(stroked.Handles.Single(h => h.Kind == HandleKind.Width).At, Is.EqualTo(new Vector2(41.5f, 0)));
        Assert.That(stroked.Handles.Single(h => h.Kind == HandleKind.Soft).At, Is.EqualTo(new Vector2(0, 41)));
        Assert.That(Drag(Stroked, h => h.Kind == HandleKind.Soft, new Vector2(0, 1)),
            Is.EqualTo("Circle(40).stroked(p, 3, 4)"));

        // Outline added points drag in local space.
        const string Outline = "Outline().added(float2(-40, 40)).added(float2(40, 40)).added(float2(0, -50))";
        List<ChainHandle> points = [.. Handles(Find(Outline)).Handles.Where(h => h.Kind == HandleKind.Point)];
        Assert.That(points.Count, Is.EqualTo(3));
        Assert.That(Drag(Outline, h => h is { Kind: HandleKind.Point, Step: 2 }, new Vector2(10, -5)),
            Is.EqualTo("Outline().added(float2(-40, 40)).added(float2(40, 40)).added(float2(10, -55))"));
    }
}
