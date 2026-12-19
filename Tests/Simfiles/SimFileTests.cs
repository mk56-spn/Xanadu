using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Xanadu.Serialisation.Simfiles;

namespace Xanadu.Tests.Simfiles;

/// <summary>StepMania songs, .sm and .ssc: the song's row, its 4-lane charts, and whose timing each chart takes.</summary>
[TestFixture]
public sealed class SimFileTests
{
    private static SimFile Read(string text) => SimFile.Read(Encoding.UTF8.GetBytes(text));

    [Test]
    public void AnSmPacksEachChartInItsNotes()
    {
        SimFile song = Read("""
            #TITLE:Night\: Drive; // the colon is meant
            #ARTIST:Someone;
            #MUSIC:night.ogg;
            #OFFSET:-0.028;
            #BPMS:0.000=172.000;
            //--------------- dance-single ---------------
            #NOTES:
                 dance-single:
                 by me:
                 Hard:
                 9:
                 0,0,0,0,0:
            1000
            0100
            ;
            #NOTES:
                 dance-double:
                 :
                 Hard:
                 9:
                 0,0,0,0,0:
            10000000
            ;
            """);

        Assert.That(song.Problems, Is.Empty);
        Assert.That((song.Title, song.Artist, song.Music), Is.EqualTo(("Night: Drive", "Someone", "night.ogg")));
        Assert.That(song.Charts, Has.Count.EqualTo(1), "other styles are left out");
        SimChart chart = song.Charts[0];
        Assert.That((chart.Difficulty, chart.Meter, chart.Description), Is.EqualTo((SimDifficulty.Hard, 9, "by me")));
        Assert.That(chart.Timing.Offset, Is.EqualTo(-0.028f));
        Assert.That(chart.Timing.Segments, Is.EqualTo(new[] { new SimSegment(0, SimSegmentKind.Bpm, 172) }));
        Assert.That(SimNotes.Read(chart.NoteText).Notes, Has.Length.EqualTo(2));
    }

    [Test]
    public void AnSscChartsOwnTimingReplacesTheSongs()
    {
        SimFile song = Read("""
            #VERSION:0.83;
            #TITLE:Split;
            #OFFSET:0.1;
            #BPMS:0=100;
            #STOPS:4=0.5;
            #NOTEDATA:;
            #STEPSTYPE:dance-single;
            #DIFFICULTY:Easy;
            #METER:3;
            #TITLE:not the song's;
            #NOTES:
            1000
            ;
            #NOTEDATA:;
            #STEPSTYPE:dance-single;
            #DIFFICULTY:Challenge;
            #METER:12;
            #BPMS:0=200;
            #STOPS:;
            #NOTES:
            0001
            ;
            """);

        Assert.That(song.Problems, Is.Empty);
        Assert.That(song.Title, Is.EqualTo("Split"));
        Assert.That(song.Charts.Select(chart => chart.Difficulty), Is.EqualTo(new[] { SimDifficulty.Easy, SimDifficulty.Challenge }));
        Assert.That(song.Charts[0].Timing.Segments, Is.EqualTo(new[]
        {
            new SimSegment(0, SimSegmentKind.Bpm, 100), new SimSegment(192, SimSegmentKind.Stop, 0.5f),
        }));
        // Its own tempo, and so none of the song's stops; the offset it didn't write is the song's.
        Assert.That(song.Charts[1].Timing.Segments, Is.EqualTo(new[] { new SimSegment(0, SimSegmentKind.Bpm, 200) }));
        Assert.That(song.Charts[1].Timing.Offset, Is.EqualTo(0.1f));
    }

    [Test]
    public void AForgottenSemicolonEndsAtTheNextLinesHash()
    {
        SimFile song = Read("#TITLE:Open\n#ARTIST:Track #1;\n#BPMS:0=120;");
        Assert.That((song.Title, song.Artist), Is.EqualTo(("Open", "Track #1")));
        Assert.That(song.Problems, Is.Empty);
    }

    [Test]
    public void AnOldFileThatIsntUtf8IsLatin1()
    {
        byte[] bytes = Encoding.Latin1.GetBytes("#TITLE:Café;#BPMS:0=120;");
        Assert.That(SimFile.Read(bytes).Title, Is.EqualTo("Café"));
    }

    [TestCase("Maniac", "", SimDifficulty.Hard)]
    [TestCase("Heavy", "Challenge", SimDifficulty.Challenge)]
    [TestCase("Oni", "", SimDifficulty.Challenge)]
    [TestCase("whatever", "", SimDifficulty.Edit)]
    public void OlderGamesDifficultyNamesAreKnown(string name, string description, SimDifficulty expected) =>
        Assert.That(Read($"#BPMS:0=120;#NOTES:dance-single:{description}:{name}:1:0:0000;").Charts[0].Difficulty, Is.EqualTo(expected));

    [Test]
    public void WhatCantBeReadIsSaidAndTheRestKept()
    {
        SimFile song = Read("#TITLE:Bent;#OFFSET:soon;#BPMS:0=120,x=3;#DELAYS:4=-1,8=0.25;#NOTES:dance-single:1000;");
        Assert.That(song.Title, Is.EqualTo("Bent"));
        Assert.That(song.Problems, Is.EqualTo(new List<string>
        {
            "a #NOTES has 2 parts, not 6",
            "#OFFSET: soon isn't a number",
            "#BPMS: x=3 isn't beat=value",
            "#DELAYS: one below 0 is left out",
        }));
    }
}
