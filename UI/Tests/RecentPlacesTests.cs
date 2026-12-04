using NUnit.Framework;
using Xanadu.Ui.Editing;

namespace Xanadu.Ui.Tests;

/// <summary>Recent files and locations: jumps count, moving line by line doesn't.</summary>
[TestFixture]
public sealed class RecentPlacesTests
{
    [Test]
    public void FilesComeMostRecentFirstOnceEach()
    {
        var recent = new RecentPlaces();
        recent.Follow("a", "one.slang", 0, 0);
        recent.Follow("a", "two.slang", 0, 0);
        recent.Follow("b", "one.slang", 0, 0);
        recent.Follow("a", "one.slang", 0, 0);
        Assert.That(recent.Files, Is.EqualTo(new (string?, string)[] { ("a", "one.slang"), ("b", "one.slang"), ("a", "two.slang") }));
    }

    [Test]
    public void AJumpRemembersWhereItLeftAndStepsDoNot()
    {
        var recent = new RecentPlaces();
        for (int line = 0; line < 20; line++)
            recent.Follow("a", "f", line, 0);
        Assert.That(recent.Spots, Is.Empty, "arrowing down is one place");

        recent.Follow("a", "f", 90, 2);
        recent.Follow("a", "g", 5, 0);
        Assert.That(recent.Spots, Is.EqualTo(new[] { new RecentPlaces.Spot("a", "f", 90, 2), new RecentPlaces.Spot("a", "f", 19, 0) }));

        recent.Follow("a", "f", 21, 0);
        recent.Follow("a", "f", 80, 0);
        Assert.That(recent.Spots[0], Is.EqualTo(new RecentPlaces.Spot("a", "f", 21, 0)));
        Assert.That(recent.Spots, Has.None.EqualTo(new RecentPlaces.Spot("a", "f", 19, 0)), "a place near one listed takes its row");
    }
}
