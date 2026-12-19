using NUnit.Framework;
using Xanadu.Ui.Editing;

namespace Xanadu.Ui.Tests;

/// <summary>Find and replace over a text: the matching options, stepping round and replacing.</summary>
[TestFixture]
public sealed class TextSearchTests
{
    private static TextBuffer Buffer(string text)
    {
        var buffer = new TextBuffer();
        buffer.Load(text);
        return buffer;
    }

    [Test]
    public void FindsEveryPlaceIgnoringCaseUnlessSetToMatch()
    {
        TextBuffer buffer = Buffer("uv UV\nfloat2 uv");
        var search = new TextSearch { Query = "uv" };
        Assert.That(search.Update(buffer), Has.Count.EqualTo(3));
        search.MatchCase = true;
        Assert.That(search.Update(buffer), Is.EqualTo(new[] { new TextMatch(0, 0, 2), new TextMatch(1, 7, 2) }));
    }

    [Test]
    public void WholeWordsSkipPartsOfNames()
    {
        TextBuffer buffer = Buffer("uv uvs myuv uv.x");
        var search = new TextSearch { Query = "uv", WholeWord = true };
        Assert.That(search.Update(buffer), Is.EqualTo(new[] { new TextMatch(0, 0, 2), new TextMatch(0, 12, 2) }));
    }

    [Test]
    public void ABadPatternIsAnErrorNotAThrow()
    {
        var search = new TextSearch { Query = "(", Regex = true };
        Assert.That(search.Update(Buffer("(a)")), Is.Empty);
        Assert.That(search.Error, Is.Not.Null);
    }

    [Test]
    public void SteppingWrapsRoundBothWays()
    {
        TextBuffer buffer = Buffer("a\nb a\na");
        var search = new TextSearch { Query = "a" };
        search.Update(buffer);
        buffer.Place(1, 0);
        int next = search.Step(buffer, forward: true);
        Assert.That(search.Matches[next], Is.EqualTo(new TextMatch(1, 2, 1)));
        search.Select(buffer, next);
        Assert.That(search.Selected(buffer), Is.EqualTo(next));
        search.Select(buffer, search.Step(buffer, forward: true));
        Assert.That(search.Step(buffer, forward: true), Is.EqualTo(0));
        buffer.Place(0, 0);
        Assert.That(search.Step(buffer, forward: false), Is.EqualTo(2));
    }

    [Test]
    public void ReplaceSelectedMovesToTheNextMatch()
    {
        TextBuffer buffer = Buffer("x = uv; y = uv;");
        var search = new TextSearch { Query = "uv" };
        search.Update(buffer);
        Assert.That(search.ReplaceSelected(buffer, "st"), Is.False, "nothing selected: it only steps");
        Assert.That(search.ReplaceSelected(buffer, "st"), Is.True);
        Assert.That(buffer.Text, Is.EqualTo("x = st; y = uv;"));
        Assert.That(buffer.SelectedText, Is.EqualTo("uv"));
    }

    [Test]
    public void ReplaceAllFillsInGroups()
    {
        TextBuffer buffer = Buffer("a.x b.x\nc.x");
        var search = new TextSearch { Query = @"(\w)\.x", Regex = true };
        Assert.That(search.ReplaceAll(buffer, "$1.y"), Is.EqualTo(3));
        Assert.That(buffer.Text, Is.EqualTo("a.y b.y\nc.y"));
    }
}
