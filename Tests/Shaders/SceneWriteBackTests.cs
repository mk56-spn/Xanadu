using System;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Editing;
using XSlang.Frames;

namespace Xanadu.Tests.Shaders;

/// <summary>An INSPECT edit written into the scene its entity came from (<see cref="SceneWriteBack"/>).</summary>
[TestFixture]
public sealed class SceneWriteBackTests
{
    private const string Source = """
        module menu;
        // the menu
        scene Menu {
            Part {
                Place(float2(0.1, 8), 2);
                Part Quit { Place(float2(3, 4), turn: -5); }
            }
        }
        """;

    private static uint Shape => FrameParser.ParseFile("menu", Source).Items.OfType<SceneBlockItem>().Single().Shape;

    private static SpinePicked Quit(uint shape) => new(1, [], [
        ("parts.Place", [new SpinePickedField("at", "(3, 4)", [3, 4], false), new SpinePickedField("turn", "-5", [-5], true, true)]),
        ("_sceneNode_Menu", [new SpinePickedField("number", "1", [1], true), new SpinePickedField("shape", "", [shape], true)])]);

    [Test]
    public void AnEditChangesItsNumbersAndLeavesTheCaretOnItsText()
    {
        var buffer = new TextBuffer();
        buffer.Load(Source);
        buffer.Place(5, 40);
        var history = new TextHistory(buffer);
        history.After(false, 0);
        string after = buffer.Lines[5][40..];

        SceneWrite write = SceneWriteBack.Written(buffer.Text, Quit(Shape), "parts.Place", "at", new Vector4(3, 1200.5f, 9, 9));
        Assert.That(write.Refused, Is.Null);
        SceneWriteBack.Put(buffer, write.Text!);
        Assert.That(buffer.Text, Is.EqualTo(Source.Replace("float2(3, 4)", "float2(3, 1200.5)")));
        Assert.That((buffer.Line, buffer.Lines[5][buffer.Column..]), Is.EqualTo((5, after)));
    }

    [Test]
    public void AWholeFieldIsReadByItsBits()
    {
        var words = new Vector4(BitConverter.Int32BitsToSingle(-12), 0, 0, 0);
        Assert.That(SceneWriteBack.Written(Source, Quit(Shape), "parts.Place", "turn", words).Text, Is.EqualTo(Source.Replace("turn: -5", "turn: -12")));
    }

    [Test]
    public void AnEntityOfAnOlderShapeOrNoSceneIsLeft()
    {
        Assert.That(SceneWriteBack.Written(Source, Quit(Shape + 1), "parts.Place", "at", default).Refused, Is.Not.Null);
        Assert.That(SceneWriteBack.SceneOf(Quit(Shape) with { Components = [] }), Is.Null);
    }
}
