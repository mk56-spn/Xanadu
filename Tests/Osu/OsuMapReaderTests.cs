using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using NUnit.Framework;
using Xanadu.Serialisation.Osu;

namespace Xanadu.Tests.Osu;

/// <summary>What a map's file says, as the rows a world draws and plays: combos, stacks, slider paths and times, ticks and samples.</summary>
[TestFixture]
public sealed class OsuMapReaderTests
{
    private const string Beat = "0,500,4,2,0,60,1,0";

    private static OsuMap Read(string objects, string timing = Beat, string more = "", IEnumerable<string>? own = null, string difficulty = "") => OsuMapReader.Read(
        OsuFile.Read(Encoding.UTF8.GetBytes($"osu file format v14\r\n\r\n[General]\r\nAudioFilename: a b.mp3\r\n[Difficulty]\r\nCircleSize:4\r\nApproachRate:9\r\nSliderMultiplier:1\r\nSliderTickRate:1\r\n{difficulty}\r\n[TimingPoints]\r\n{timing}\r\n{more}\r\n[HitObjects]\r\n{objects}")),
        (own ?? []).ToHashSet(), new HashSet<string> { "soft-hitnormal", "soft-hitclap", "normal-hitclap", "soft-slidertick" });

    [Test]
    public void ACombosNumbersStartAgainAndSkippedColoursCount()
    {
        OsuMap map = Read("0,0,1000,1,0\n100,0,2000,1,0\n200,0,3000,5,0\n256,192,4000,12,0,5000\n300,0,6000,37,0");
        Assert.That(map.Objects.Select(o => (o.Combo, o.Number, o.Kind)), Is.EqualTo(new[]
        {
            (1u, 1u, OsuKind.Circle), (1u, 2u, OsuKind.Circle), (2u, 1u, OsuKind.Circle), (2u, 0u, OsuKind.Spinner), (5u, 1u, OsuKind.Circle),
        }));
        Assert.That(map.Audio, Is.EqualTo("a b.mp3"));
        Assert.That(map.Combo, Is.EqualTo(new[] { 1f, 2f, 3f, 5f, 6f }), "a spinner counts when it ends");
    }

    [Test]
    public void ASliderTakesItsTimeFromTheBeatAndItsSpeed()
    {
        OsuObject slow = Read("0,0,1000,2,0,L|200:0,1,200").Objects[0], fast = Read("0,0,1000,2,0,L|200:0,2,200", $"{Beat}\n900,-50,4,2,0,60,0,0").Objects[0];
        Assert.That((slow.End, slow.Slides, slow.Pieces), Is.EqualTo((2f, 1u, 1u)));
        Assert.That((fast.End, fast.Slides), Is.EqualTo((2f, 2u)), "there and back at twice the speed");
    }

    [TestCase("L|100:0", 150, 150f, 0f)]
    [TestCase("L|100:0", 50, 50f, 0f)]
    [TestCase("B|100:0|100:0|100:100", 200, 100f, 100f)]
    [TestCase("P|50:50|100:0", 157.0796, 100f, 0f)]
    public void ASlidersPathIsAsLongAsItSays(string shape, double length, float x, float y)
    {
        OsuMap map = Read($"0,0,1000,2,0,{shape},1,{length.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        Assert.That(Vector2.Distance(map.Curves[^1], new Vector2(x, y)), Is.LessThan(0.05f));
        Assert.That(map.Curves, Has.Length.EqualTo((int)map.Objects[0].Pieces + 1));
    }

    [Test]
    public void TicksCountInTheComboAndSoundWithTheirOwnSample()
    {
        OsuMap map = Read("0,0,1000,2,0,L|250:0,1,250");
        Assert.That(map.Combo, Is.EqualTo(new[] { 1f, 1.5f, 2f, 2.25f }).Within(1e-5f));
        Assert.That(map.Hits.Count(hit => hit.Skin != OsuHit.None && map.Sounds[(int)hit.Skin].Name == "soft-slidertick"), Is.EqualTo(2));
    }

    [Test]
    public void CirclesInOnePlaceStack()
    {
        OsuMap map = Read("100,100,1000,1,0\n100,100,1100,1,0\n100,100,1200,1,0");
        float step = map.Objects[2].Head.X - map.Objects[1].Head.X;
        Assert.That(map.Objects[2].Head, Is.EqualTo(new Vector2(100, 100)));
        Assert.That(step, Is.EqualTo(6.4f * map.Radius / 64).Within(1e-4f));
        Assert.That(map.Objects[1].Head.X - map.Objects[0].Head.X, Is.EqualTo(step).Within(1e-4f));
    }

    [Test]
    public void AHitPlaysTheMapsSampleOfItsPointAndTheSkinsBesideIt()
    {
        OsuMap map = Read("0,0,1000,1,8\n0,0,2000,1,8,1:0:3:40:\n0,0,3000,1,0", "0,500,4,2,7,60,1,0\n2900,-100,4,2,0,60,0,0",
            own: ["soft-hitnormal7", "soft-hitclap7", "normal-hitclap3", "soft-hitnormal"]);
        string[] Names(float time) => [.. map.Hits.Where(hit => hit.Time == time).Select(hit => $"{Name(hit.Own)} {Name(hit.Skin)} {hit.Volume:0.0}")];
        string Name(uint sound) => sound == OsuHit.None ? "-" : map.Sounds[(int)sound].Name;
        Assert.That(Names(1), Is.EquivalentTo(new[] { "soft-hitnormal7 soft-hitnormal 0.6", "soft-hitclap7 soft-hitclap 0.6" }));
        Assert.That(Names(2), Is.EquivalentTo(new[] { "- soft-hitnormal 0.4", "normal-hitclap3 normal-hitclap 0.4" }));
        Assert.That(Names(3), Is.EquivalentTo(new[] { "- soft-hitnormal 0.6" }), "index 0 is the skin's, whatever the map has");
        Assert.That(map.Sounds[0], Is.EqualTo(new OsuSound("soft-hitnormal", false)));
    }

    [Test]
    public void ColoursKiaiAndBreaksAreRead()
    {
        OsuMap map = Read("0,0,1000,1,0\n0,0,9000,1,0", "0,500,4,2,0,60,1,0\n2000,-100,4,2,0,60,0,1\n3000,-50,4,2,0,60,0,1\n4000,-100,4,2,0,60,0,0",
            "[Events]\n//Break Periods\n2,1200,1300\n2,5000,8000\n[Colours]\nCombo1 : 227,224,214\nCombo2 : 101,181,218\nCombo3 : 41,100,173\nSliderBorder : 0,0,0");
        Assert.That(map.Colours.Select(c => c * 255), Is.EqualTo(new[] { new Vector4(227, 224, 214, 255), new Vector4(101, 181, 218, 255), new Vector4(41, 100, 173, 255) })
            .Using<Vector4>((a, b) => Vector4.Distance(a, b) < 0.01f));
        Assert.That(map.Kiai, Is.EqualTo(new[] { new OsuKiai(2, 4, 0, 0.5f) }), "one part while the beat stays the same");
        Assert.That(map.Breaks, Is.EqualTo(new[] { new OsuBreak(5, 8) }), "a short gap isn't a break");
    }

    [Test]
    public void AnotherModesMapOrAnEmptyOneIsNotListed()
    {
        Assert.That(OsuMapReader.List("k", OsuFile.Read("[General]\nMode: 3\n[HitObjects]\n0,0,1000,1,0"u8)), Is.Null);
        Assert.That(OsuMapReader.List("k", OsuFile.Read("[Metadata]\nTitle:t:u\n[HitObjects]\n"u8)), Is.Null);
        Assert.That(OsuMapReader.List("k", OsuFile.Read("[Metadata]\nTitle:t:u\nVersion:v\n[HitObjects]\n0,0,1500,1,0"u8)), Is.EqualTo(new OsuListed("k", "t:u", "", "v", "", 1, 1.5f)));
    }

    [Test]
    public void BrokenLinesAreLeftOut()
    {
        OsuMap map = Read("nonsense\n0,0,1000,2,0,B\n1,2,NaN,1,0\n5,5,2000,2,0,L|5:5,1,0", "x,y\n0,NaN,4\n0,500,4,2,0,60,1,0");
        Assert.That(map.Objects.Select(o => o.Kind), Is.All.EqualTo(OsuKind.Circle));
        Assert.That(map.Objects.All(o => float.IsFinite(o.Start) && float.IsFinite(o.Head.X)));
    }
}
