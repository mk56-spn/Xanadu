using System.Collections.Generic;
using NUnit.Framework;
using Xanadu.Ui.Editing;

namespace Xanadu.Ui.Tests;

/// <summary>Which lines differ between an old and a new text: removed, added, or changed where one replaced the other.</summary>
[TestFixture]
public sealed class LineDiffTests
{
    private static LineDiff Of(string old, string now) => LineDiff.Of(old.Split('\n'), now.Split('\n'));

    [Test]
    public void TheSameTextHasNoChanges()
    {
        LineDiff diff = Of("a\nb\nc", "a\nb\nc");
        Assert.That(diff.Old, Is.Empty);
        Assert.That(diff.New, Is.Empty);
    }

    [Test]
    public void ALineAddedInTheMiddleIsAddedOnTheNewSideOnly()
    {
        LineDiff diff = Of("a\nb\nc", "a\nb\nx\nc");
        Assert.That(diff.Old, Is.Empty);
        Assert.That(diff.New, Is.EqualTo(new Dictionary<int, LineChange> { [2] = LineChange.Added }));
        Assert.That((diff.Added, diff.Removed), Is.EqualTo((1, 0)));
    }

    [Test]
    public void ALineRemovedIsRemovedOnTheOldSideOnly()
    {
        LineDiff diff = Of("a\nb\nc\nd", "a\nc\nd");
        Assert.That(diff.Old, Is.EqualTo(new Dictionary<int, LineChange> { [1] = LineChange.Removed }));
        Assert.That(diff.New, Is.Empty);
    }

    [Test]
    public void ALineRewrittenIsChangedOnBothSides()
    {
        LineDiff diff = Of("a\nb\nc", "a\nB\nc");
        Assert.That(diff.Old, Is.EqualTo(new Dictionary<int, LineChange> { [1] = LineChange.Changed }));
        Assert.That(diff.New, Is.EqualTo(new Dictionary<int, LineChange> { [1] = LineChange.Changed }));
    }

    [Test]
    public void MoreLinesInThanOutPairAsManyAsTheyCanTheRestAdded()
    {
        LineDiff diff = Of("a\nb\nz", "a\nx\ny\nz");
        Assert.That(diff.Old, Is.EqualTo(new Dictionary<int, LineChange> { [1] = LineChange.Changed }));
        Assert.That(diff.New, Is.EqualTo(new Dictionary<int, LineChange> { [1] = LineChange.Changed, [2] = LineChange.Added }));
    }

    [Test]
    public void SeparateChangesStaySeparate()
    {
        LineDiff diff = Of("1\n2\n3\n4\n5\n6", "0\n1\n2\n4\n5\n6\n7");
        Assert.That(diff.Old, Is.EqualTo(new Dictionary<int, LineChange> { [2] = LineChange.Removed }));
        Assert.That(diff.New, Is.EqualTo(new Dictionary<int, LineChange> { [0] = LineChange.Added, [6] = LineChange.Added }));
    }

    [Test]
    public void EverythingNewAgainstNothing()
    {
        LineDiff diff = LineDiff.Of([], ["a", "b"]);
        Assert.That(diff.New.Count, Is.EqualTo(2));
        Assert.That(diff.Old, Is.Empty);
    }
}
