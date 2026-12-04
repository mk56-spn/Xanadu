using NUnit.Framework;
using Xanadu.Ui.Editing;

namespace Xanadu.Ui.Tests;

/// <summary>A template being filled in: Tab and Shift+Tab between its fields, linked fields edited together, Enter to the end.</summary>
[TestFixture]
public sealed class LiveTemplateTests
{
    private const string For = "for (int $i$ = 0; $i$ < $count=n$; $i$++)\n{\n    $END$\n}";

    private static (TextBuffer Buffer, LiveTemplate Template) Inserted(string before, string body)
    {
        var buffer = new TextBuffer();
        buffer.Load(before);
        buffer.Place(buffer.Lines.Count - 1, buffer.Lines[^1].Length);
        var template = new LiveTemplate();
        template.Insert(buffer, TextTemplate.Expand(body, "    "));
        return (buffer, template);
    }

    /// <summary>Types into the buffer as the editor does, then lets the template follow the edit.</summary>
    private static void Type(TextBuffer buffer, LiveTemplate template, string text)
    {
        buffer.Insert(text);
        template.Follow(buffer);
    }

    [Test]
    public void InsertingSelectsTheFirstField()
    {
        (TextBuffer buffer, LiveTemplate template) = Inserted("{\n    ", For);

        Assert.That(template.Active, Is.True);
        Assert.That(template.Current, Is.EqualTo("i"));
        Assert.That(buffer.SelectedText, Is.EqualTo("i"));
        Assert.That(buffer.Lines[1], Is.EqualTo("    for (int i = 0; i < n; i++)"));
    }

    [Test]
    public void TypingIntoAFieldChangesEveryPlaceOfItsName()
    {
        (TextBuffer buffer, LiveTemplate template) = Inserted("{\n    ", For);

        Type(buffer, template, "row");
        Assert.That(buffer.Lines[1], Is.EqualTo("    for (int row = 0; row < n; row++)"));
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((1, 16)));

        buffer.Backspace();
        template.Follow(buffer);
        Assert.That(buffer.Lines[1], Is.EqualTo("    for (int ro = 0; ro < n; ro++)"));
        Assert.That(template.Active, Is.True);
    }

    [Test]
    public void TabMovesOnShiftTabBackAndPastTheLastToTheEnd()
    {
        (TextBuffer buffer, LiveTemplate template) = Inserted("{\n    ", For);
        Type(buffer, template, "k");

        template.Move(buffer, 1);
        Assert.That(template.Current, Is.EqualTo("count"));
        Assert.That(buffer.SelectedText, Is.EqualTo("n"));
        Type(buffer, template, "64");
        Assert.That(buffer.Lines[1], Is.EqualTo("    for (int k = 0; k < 64; k++)"));

        template.Move(buffer, -1);
        Assert.That(buffer.SelectedText, Is.EqualTo("k"));
        template.Move(buffer, 1);
        template.Move(buffer, 1);
        Assert.That(template.Active, Is.False);
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((3, 8)));
    }

    [Test]
    public void FinishGoesToTheEnd()
    {
        (TextBuffer buffer, LiveTemplate template) = Inserted("{\n    ", "if ($condition$)\n{\n    $END$\n}");
        Type(buffer, template, "x > 1");

        template.Finish(buffer);
        Assert.That(template.Active, Is.False);
        Assert.That(buffer.Text, Is.EqualTo("{\n    if (x > 1)\n    {\n        \n    }"));
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((3, 8)));
    }

    [Test]
    public void ABodyWithoutFieldsPutsTheCaretAtItsEnd()
    {
        (TextBuffer buffer, LiveTemplate template) = Inserted("", "float4 shade(Canvas canvas)\n{\n    $END$\n}");
        Assert.That(template.Active, Is.False);
        Assert.That((buffer.Line, buffer.Column), Is.EqualTo((2, 8)));
    }

    [Test]
    public void LeavingTheFieldOrAnEditElsewhereStopsIt()
    {
        (TextBuffer buffer, LiveTemplate template) = Inserted("{\n    ", For);
        buffer.Place(0, 0);
        template.Follow(buffer);
        Assert.That(template.Active, Is.False);

        (buffer, template) = Inserted("{\n    ", For);
        buffer.Edit(0, 0, 0, "x");
        buffer.Place(1, 13);
        template.Follow(buffer);
        Assert.That(template.Active, Is.False);
    }
}
