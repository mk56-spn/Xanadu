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
    /// Constructor parameters no handle kind covers yet (K2's count, ratio, offset and line-relative width grips), by
    /// shape. The list only shrinks: a new shape tags its parameters.
    /// </summary>
    private static readonly Dictionary<string, string[]> Untagged = new()
    {
        ["Line"] = ["width"],
        ["CornerBox"] = ["corners"],
        ["Cross"] = ["size", "radius"],
        ["Parallelogram"] = ["width", "height", "skew"],
        ["Moon"] = ["bite", "offset"],
        ["Polygon"] = ["sides"],
        ["Star"] = ["points", "sharpness"],
        ["Trapezoid"] = ["bottom", "top", "height"],
        ["Spike"] = ["width", "height"],
        ["Heart"] = ["size"],
        ["Vesica"] = ["radius", "offset"],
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
}
