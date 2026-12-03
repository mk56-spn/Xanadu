using NUnit.Framework;
using Xanadu.Ui.Editing;

namespace Xanadu.Ui.Tests;

/// <summary>The pickers' ranking: letters in order, word starts and whole matches first.</summary>
[TestFixture]
public sealed class FuzzyMatchTests
{
    [Test]
    public void LettersMustComeInOrder()
    {
        Assert.That(FuzzyMatch.Score("canvas/draws.slang", "cdraw"), Is.Not.Null);
        Assert.That(FuzzyMatch.Score("draws", "swd"), Is.Null);
    }

    [Test]
    public void InitialsOfWordsBeatScatteredLetters()
    {
        Assert.That(FuzzyMatch.Score("shade_signature_names", "ssn"), Is.GreaterThan(FuzzyMatch.Score("sessions", "ssn")));
        Assert.That(FuzzyMatch.Score("normY", "ny"), Is.Not.Null);
    }

    [Test]
    public void AWholeMatchRanksFirstAndTiesKeepTheirOrder()
    {
        string[] names = ["Game/rift_flare", "Lab/flags", "Game/flare", "xanadu/flare.slang"];
        Assert.That(FuzzyMatch.Rank(names, name => name, "flare")[0], Is.EqualTo("Game/flare"));
        Assert.That(FuzzyMatch.Rank(names, name => name, ""), Is.EqualTo(names));
    }
}
