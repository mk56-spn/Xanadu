using NUnit.Framework;
using Xanadu.Ui.Editing;

namespace Xanadu.Ui.Tests;

/// <summary>Brackets and quotes typed in pairs, stepped over, wrapped round a selection and deleted together.</summary>
[TestFixture]
public sealed class TextPairsTests
{
    private static TextBuffer Buffer(string text, int line, int column)
    {
        var buffer = new TextBuffer();
        buffer.Load(text);
        buffer.Place(line, column);
        return buffer;
    }

    private static void Type(TextBuffer buffer, string text)
    {
        foreach (char c in text)
            TextPairs.Type(buffer, c.ToString());
    }

    [Test]
    public void OpenersCloseAndClosersStepOver()
    {
        TextBuffer buffer = Buffer("float a = ;", 0, 10);
        Type(buffer, "max(b[0], c)");
        Assert.That(buffer.Text, Is.EqualTo("float a = max(b[0], c);"));
        Assert.That(buffer.Column, Is.EqualTo(22));
    }

    [Test]
    public void NoCloserInFrontOfAWord()
    {
        TextBuffer buffer = Buffer("x = uv;", 0, 4);
        Type(buffer, "(");
        Assert.That(buffer.Text, Is.EqualTo("x = (uv;"));
    }

    [Test]
    public void QuotesPairAndStepOver()
    {
        TextBuffer buffer = Buffer("print();", 0, 6);
        Type(buffer, "\"a = {}\"");
        Assert.That(buffer.Text, Is.EqualTo("print(\"a = {}\");"));
    }

    [Test]
    public void AnOpenerWrapsTheSelection()
    {
        TextBuffer buffer = Buffer("a = b * c;", 0, 4);
        buffer.Place(0, 9, extend: true);
        Type(buffer, "(");
        Assert.That(buffer.Text, Is.EqualTo("a = (b * c);"));
        Assert.That(buffer.SelectedText, Is.EqualTo("b * c"));
    }

    [Test]
    public void BackspaceTakesAnEmptyPair()
    {
        TextBuffer buffer = Buffer("f();", 0, 2);
        TextPairs.Backspace(buffer);
        Assert.That(buffer.Text, Is.EqualTo("f;"));
    }

    [Test]
    public void EnterBetweenBracesOpensABlock()
    {
        TextBuffer buffer = Buffer("    if (a) {}", 0, 12);
        TextPairs.Enter(buffer, 8);
        Assert.That(buffer.Text, Is.EqualTo("    if (a) {\n        \n    }"));
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((1, 8)));
    }
}
