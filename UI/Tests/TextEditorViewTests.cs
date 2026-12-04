using NUnit.Framework;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Rect2 = Xanadu.Core.Maths.Rect2;

namespace Xanadu.Ui.Tests;

[TestFixture]
public sealed class TextEditorViewTests
{
    [Test]
    public void ZoomStepsAlongTheTypeScaleAndStopsAtItsEnds()
    {
        Assert.That(TextEditorView.Zoom(UiType.Small, 1), Is.EqualTo(UiType.Body));
        Assert.That(TextEditorView.Zoom(UiType.Small, -1), Is.EqualTo(UiType.Caption));
        Assert.That(TextEditorView.Zoom(UiType.Caption, -3), Is.EqualTo(UiType.Caption));
        Assert.That(TextEditorView.Zoom(UiType.Heading, 2), Is.EqualTo(UiType.Heading));
        Assert.That(TextEditorView.Zoom(15, 0), Is.EqualTo(UiType.Small), "a size off the scale starts from the nearest");
    }

    [TestCase(0, 10, 40, 0, TestName = "AColumnInViewLeavesTheScrollAlone")]
    [TestCase(0, 38, 40, 3, TestName = "AColumnNearTheRightEdgeScrollsJustPastTheMargin")]
    [TestCase(30, 31, 40, 27, TestName = "AColumnNearTheLeftEdgeScrollsBackByTheMargin")]
    [TestCase(30, 2, 40, 0, TestName = "NeverScrollsLeftOfTheFirstColumn")]
    public void KeepInView(int first, int column, int visible, int expected) =>
        Assert.That(TextEditorView.KeepInView(first, column, visible), Is.EqualTo(expected));

    [Test]
    public void TheRulerSpreadsTheWholeTextOverItsHeight()
    {
        Rect2 strip = TextEditorView.Ruler(new Rect2(100, 50, 400, 200));
        Assert.That(strip, Is.EqualTo(new Rect2(500 - TextEditorView.RulerWidth, 50, TextEditorView.RulerWidth, 200)));
        Assert.That(TextEditorView.RulerY(strip, 50, 100), Is.EqualTo(150));
        Assert.That(TextEditorView.RulerLine(strip, 150, 100), Is.EqualTo(50));
        Assert.That(TextEditorView.RulerLine(strip, 0, 100), Is.Zero);
        Assert.That(TextEditorView.RulerLine(strip, 999, 100), Is.EqualTo(99));
        Assert.That(TextEditorView.RulerHeight(strip, 1, 10000), Is.EqualTo(TextEditorView.MarkHeight));
    }

    [Test]
    public void ZoomingScalesTheLineTheGutterAndTheColumns()
    {
        var small = new TextEditorLayout(new Rect2(0, 0, 800, 400));
        var large = new TextEditorLayout(new Rect2(0, 0, 800, 400), UiType.Heading);

        Assert.That(small.LineHeight, Is.EqualTo(20));
        Assert.That(small.Gutter, Is.EqualTo(44));
        Assert.That(large.LineHeight, Is.EqualTo(40));
        Assert.That(large.Gutter, Is.EqualTo(88));
        Assert.That(large.CharWidth, Is.GreaterThan(small.CharWidth));
        Assert.That(large.VisibleRows, Is.LessThan(small.VisibleRows));
        Assert.That(large.VisibleColumns, Is.LessThan(small.VisibleColumns));
    }

    [Test]
    public void ScrollingSidewaysMovesTheTextButNotTheGutter()
    {
        var layout = new TextEditorLayout(new Rect2(0, 0, 400, 200));
        float edge = layout.TextEdge;
        layout.FirstColumn = 10;

        Assert.That(layout.TextEdge, Is.EqualTo(edge));
        Assert.That(layout.TextLeft, Is.EqualTo(edge - 10 * layout.CharWidth));
    }

    [Test]
    public void SidewaysScrollStopsWhereTheLongestLineFits()
    {
        var layout = new TextEditorLayout(new Rect2(0, 0, 400, 200));
        var buffer = new TextBuffer();
        buffer.Load(new string('x', 100) + "\nshort");

        layout.ScrollColumns(buffer, 1000);

        Assert.That(layout.FirstColumn, Is.EqualTo(TextEditorView.MostFirstColumn(100, layout.VisibleColumns)));
        Assert.That(layout.FirstColumn + layout.VisibleColumns, Is.EqualTo(100 + TextEditorView.SideMargin));
    }

    [Test]
    public void RevealingAColumnPastTheRightEdgeScrollsToIt()
    {
        var layout = new TextEditorLayout(new Rect2(0, 0, 400, 200));
        var buffer = new TextBuffer();
        buffer.Load(new string('x', 200));

        layout.RevealColumn(buffer, 0, 150);

        Assert.That(layout.FirstColumn, Is.EqualTo(150 + TextEditorView.SideMargin - layout.VisibleColumns + 1));
        layout.RevealColumn(buffer, 0, 0);
        Assert.That(layout.FirstColumn, Is.Zero);
    }
}
