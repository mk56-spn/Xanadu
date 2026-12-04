using System.Linq;
using NUnit.Framework;
using Xanadu.Ui.Editing;

namespace Xanadu.Ui.Tests;

/// <summary>Surround With: statements round lines, calls round text.</summary>
[TestFixture]
public sealed class TextSurroundTests
{
    private static TextSurround.Wrap Named(string name) => TextSurround.All.First(wrap => wrap.Name == name);

    [Test]
    public void IfGoesRoundTheSelectedLinesAndTheCaretWaitsForTheCondition()
    {
        var buffer = new TextBuffer();
        buffer.Load("void f()\n{\n    a = 1;\n\n    b = 2;\n}");
        buffer.Place(2, 3);
        buffer.Place(5, 0, extend: true);
        TextSurround.Apply(buffer, Named("if"));
        Assert.That(buffer.Text, Is.EqualTo("void f()\n{\n    if ()\n    {\n        a = 1;\n\n        b = 2;\n    }\n}"));
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((2, 8)));
    }

    [Test]
    public void WithoutASelectionACallTakesTheWordAndAStatementTheLine()
    {
        var buffer = new TextBuffer();
        buffer.Load("x = d * 2;");
        buffer.Place(0, 4);
        TextSurround.Apply(buffer, Named("saturate"));
        Assert.That(buffer.Text, Is.EqualTo("x = saturate(d) * 2;"));

        TextSurround.Apply(buffer, Named("{ } block"));
        Assert.That(buffer.Text, Is.EqualTo("{\n    x = saturate(d) * 2;\n}"));
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((0, 1)));
    }
}
