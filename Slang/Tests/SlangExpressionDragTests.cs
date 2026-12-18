using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Stage K3 slice 1: dragging worked-out expressions (solve for a literal) and shapes across statements.</summary>
[TestFixture, Parallelizable(ParallelScope.Self)]
public sealed class SlangExpressionDragTests
{
    private static readonly Vector2 Canvas = new(400, 300);
    private SlangCompletions _completions = null!;
    private SlangHandleTags _tags = null!;

    [OneTimeSetUp]
    public void Build()
    {
        _completions = SlangCompletions.FromSources(ShippedLibrary.Sources, ShaderConstants.FromSources(ShippedLibrary.Sources), []);
        _tags = SlangHandleTags.FromSources(ShippedLibrary.Sources);
    }

    private (string Code, HandleEdit Edit) Drag(string code, Func<ChainHandle, bool> which, Vector2 by, Func<string, float[]?>? values = null)
    {
        ShapeChain chain = SlangShapeChains.Find(code, _tags, values ?? (_ => null))[0];
        ChainHandles handles = SlangHandles.Of(chain, _tags, _completions.ParameterNames, Canvas)!;
        ChainHandle handle = handles.Handles.Single(which);
        SlangHandleDrag drag = SlangHandleDrag.Take(handles, handle, handle.At, _completions.ParameterNames);
        HandleEdit edit = drag.Edit(chain, drag.Pull(handle.At + by, Canvas), _completions.ParameterNames)!.Value;
        string updated = edit.Uniform is null ? code[..edit.From] + edit.Text + code[edit.To..] : code;
        return (updated, edit);
    }

    [Test]
    public void WorkedOutScalarExpressionSolvesForLocalLiteral()
    {
        const string Code = "float size = 30; Circle(size * 2);";
        ShapeChain chain = SlangShapeChains.Find(Code, _tags, _ => null)[0];
        ChainHandle radius = SlangHandles.Of(chain, _tags, _completions.ParameterNames, Canvas)!.Handles.Single(h => h.Kind == HandleKind.Radius);
        Assert.That(radius.At, Is.EqualTo(new Vector2(60, 0)));
        Assert.That(radius.Hint, Is.EqualTo("drags 30 (size) in size * 2"));

        (string updated, _) = Drag(Code, h => h.Kind == HandleKind.Radius, new Vector2(20, 0));
        Assert.That(updated, Is.EqualTo("float size = 40; Circle(size * 2);"));
    }

    [Test]
    public void WorkedOutVectorOffsetDragsTheAddedLiteral()
    {
        const string Code = "float2 base = float2(10, 20); Circle(30).moved(base + float2(0, 40));";
        ShapeChain chain = SlangShapeChains.Find(Code, _tags, _ => null)[0];
        ChainHandle move = SlangHandles.Of(chain, _tags, _completions.ParameterNames, Canvas)!.Handles.Single(h => h.Kind == HandleKind.Move);
        Assert.That(move.At, Is.EqualTo(new Vector2(10, 60)));
        Assert.That(move.Hint, Is.EqualTo("drags float2(0, 40) in base + float2(0, 40)"));

        (string updated, _) = Drag(Code, h => h.Kind == HandleKind.Move, new Vector2(5, -10));
        Assert.That(updated, Is.EqualTo("float2 base = float2(10, 20); Circle(30).moved(base + float2(5, 30));"));
    }

    [Test]
    public void WorkedOutExpressionWithTunedUniformSolvesForTheUniform()
    {
        const string Code = "Circle(uSize * 2)";
        (_, HandleEdit edit) = Drag(Code, h => h.Kind == HandleKind.Radius, new Vector2(10, 0),
            name => name == "uSize" ? [25f] : null);
        Assert.That(edit.Uniform, Is.EqualTo("uSize"));
        Assert.That(edit.Value[0], Is.EqualTo(30f).Within(1e-3f));
    }

    [Test]
    public void InlineAdditiveLiteralIsDragged()
    {
        (string updated, _) = Drag("Circle(20 + 15)", h => h.Kind == HandleKind.Radius, new Vector2(5, 0));
        Assert.That(updated, Is.EqualTo("Circle(20 + 20)"));
    }

    [Test]
    public void DragLiftLiftsSharedLocalTargetOnceAndCompiles()
    {
        const string Shader = """
            import xanadu;
            float4 shade(Canvas canvas)
            {
                colour c = colours.navy;
                float size = 30;
                c.paint(Circle(size * 2), colours.gold);
                c.paint(Circle(size + 10).moved(float2(80, 0)), colours.white);
                return c;
            }
            """;
        SlangDragLift lift = SlangDragLift.Of(Shader, _tags, _completions.ParameterNames, _ => null);
        ShippedLibrary.UseForCompiling();
        Assert.DoesNotThrow(() => SlangShaders.CompileEffectBody("k3-lifted", lift.Text));
    }

    [Test]
    public void InPlaceStatementsPlaceDragAndSiteCleanly()
    {
        const string Shader = """
            import xanadu;
            float4 shade(Canvas canvas)
            {
                colour c = colours.navy;
                Circle dot = Circle(30);
                dot.move(float2(40, 0));
                dot.rotate(0.5);
                c.paint(dot, colours.gold);
                return c;
            }
            """;
        ShapeChain chain = SlangShapeChains.Find(Shader, _tags, _ => null)[0];
        ChainHandles handles = SlangHandles.Of(chain, _tags, _completions.ParameterNames, Canvas)!;
        Assert.That(handles.Origin, Is.EqualTo(new Vector2(40, 0)));
        Assert.That(handles.Placement.Angle, Is.EqualTo(0.5f).Within(1e-4f));
        Assert.That(chain.Holds(Shader.IndexOf("dot.move", StringComparison.Ordinal) + 5), Is.True, "caret on dot.move selects dot");

        (string updated, _) = Drag(Shader, h => h.Kind == HandleKind.Move, new Vector2(10, -5));
        Assert.That(updated, Does.Contain("dot.move(float2(50, -5));"));

        string sited = ShapeSites.Sited(Shader, _tags);
        Assert.That(sited, Does.Contain("Circle(30).xanaduShapeSite(0);"));
        ShippedLibrary.UseForCompiling();
        Assert.DoesNotThrow(() => SlangShaders.CompileEffectBody("k3-statements-sited", sited));
    }

    [Test]
    public void ReassignedVariableAndBareOutlineAddStatementsDrag()
    {
        const string Reassigned = "let b = Box(float2(60, 40)); b = b.moved(float2(10, 20));";
        (string moved, _) = Drag(Reassigned, h => h.Kind == HandleKind.Move, new Vector2(5, -10));
        Assert.That(moved, Is.EqualTo("let b = Box(float2(60, 40)); b = b.moved(float2(15, 10));"));

        const string BareOutline = "Outline h; h.add(float2(-40, 40)); h.add(float2(40, 40)); h.add(float2(0, -50));";
        ShapeChain outline = SlangShapeChains.Find(BareOutline, _tags, _ => null)[0];
        List<ChainHandle> points = [.. SlangHandles.Of(outline, _tags, _completions.ParameterNames, Canvas)!.Handles.Where(h => h.Kind == HandleKind.Point)];
        Assert.That(points.Count, Is.EqualTo(3));
        (string editedOutline, _) = Drag(BareOutline, h => h is { Kind: HandleKind.Point, Step: 2 }, new Vector2(10, -5));
        Assert.That(editedOutline, Is.EqualTo("Outline h; h.add(float2(-40, 40)); h.add(float2(40, 40)); h.add(float2(10, -55));"));
    }
}
