using System.Linq;
using NUnit.Framework;
using Xanadu.Serialisation.Simfiles;

namespace Xanadu.Tests.Simfiles;

/// <summary>A chart's notes on exact rows: measures of any number of lines, holds with their ends, and what files add to a line.</summary>
[TestFixture]
public sealed class SimNotesTests
{
    private static SimNote Tap(int row, int lane) => new(row, lane, SimNoteKind.Tap, row);

    [Test]
    public void AMeasuresLinesShareItEvenly()
    {
        (SimNote[] notes, var problems) = SimNotes.Read("1000\n0000\n0100\n0000\n,\n\n0010\n0000\n0001\n,\n");
        Assert.That(problems, Is.Empty);
        // Four lines are beats (48 rows); three are 64 apart.
        Assert.That(notes, Is.EqualTo(new[] { Tap(0, 0), Tap(96, 1), Tap(192, 2), Tap(192 + 128, 3) }));
    }

    [Test]
    public void ALineBetweenRowsGoesToTheEvenOne()
    {
        // 128 lines are 1.5 rows apart.
        string text = string.Join('\n', Enumerable.Range(0, 128).Select(line => line is 1 or 3 ? "1000" : "0000"));
        Assert.That(SimNotes.Read(text).Notes.Select(note => note.Row), Is.EqualTo(new[] { 2, 4 }));
    }

    [Test]
    public void HoldsAndRollsRunToTheirEnds()
    {
        (SimNote[] notes, var problems) = SimNotes.Read("2400\n0010\n3000\n0300\n,\nM000");
        Assert.That(problems, Is.Empty);
        Assert.That(notes, Is.EqualTo(new[]
        {
            new SimNote(0, 0, SimNoteKind.Hold, 96),
            new SimNote(0, 1, SimNoteKind.Roll, 144),
            Tap(48, 2),
            new SimNote(192, 0, SimNoteKind.Mine, 192),
        }));
    }

    [Test]
    public void AHoldWithNoEndIsLeftOutAndSaid()
    {
        (SimNote[] notes, var problems) = SimNotes.Read("2002\n1000\n3000\n0000");
        Assert.That(notes, Is.EqualTo(new[] { Tap(48, 0) }));
        Assert.That(problems, Is.EqualTo(new[]
        {
            "beat 0, lane 1: a hold with no end is left out",
            "beat 2, lane 1: an end with no hold",
            "beat 0, lane 4: a hold with no end is left out",
        }));
    }

    [Test]
    public void KeysoundsAndAttacksAreNotLanes() =>
        Assert.That(SimNotes.Read("1[12]01{x:1.0}0").Notes, Is.EqualTo(new[] { Tap(0, 0), Tap(0, 2) }));

    [Test]
    public void LiftsFakesAndUnknownNotesAreSaid()
    {
        (SimNote[] notes, var problems) = SimNotes.Read("LF1?");
        Assert.That(notes, Is.EqualTo(new[] { Tap(0, 2) }));
        Assert.That(problems, Is.EqualTo(new[] { "beat 0, lane 4: '?' isn't a note", "1 lifts and 1 fakes are left out" }));
    }
}
