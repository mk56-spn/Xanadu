using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Stage K2's handle kinds: angles, widths and reaches, on constructors and on steps, read with the shipped library.</summary>
[TestFixture]
public sealed class SlangStepHandlesTests
{
    private static readonly Vector2 Canvas = new(400, 300);
    private SlangCompletions _completions = null!;
    private SlangHandleTags _tags = null!;

    /// <summary>
    /// Constructor parameters no handle kind covers yet (grips K2 has no kind for yet: line-relative widths, a corner per corner, a bite's radius, a power), by
    /// shape. The list only shrinks: a new shape tags its parameters.
    /// </summary>
    private static readonly Dictionary<string, string[]> Untagged = new()
    {
        ["Line"] = ["width"],
        ["CornerBox"] = ["corners"],
        ["Parallelogram"] = ["skew"],
        ["Moon"] = ["bite"],
        ["Trapezoid"] = ["bottom", "top"],
        ["Vesica"] = ["radius"],
        ["Saltire"] = ["size", "thickness"],
        ["TaperedLine"] = ["widthA", "widthB"],
        ["Arch"] = ["width"],
        ["Squircle"] = ["power"],
        ["Egg"] = ["tip"],
    };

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
}
