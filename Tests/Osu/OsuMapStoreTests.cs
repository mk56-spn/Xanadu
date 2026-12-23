using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Xanadu.Serialisation.Osu;
using Xanadu.Storage.Osu;

namespace Xanadu.Tests.Osu;

/// <summary>The maps folder: what it lists, what it unpacks, and what it does about files it can't read.</summary>
[TestFixture, FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class OsuMapStoreTests
{
    private readonly string _root = Directory.CreateTempSubdirectory("osu-maps").FullName;

    [TearDown]
    public void Clear() => Directory.Delete(_root, true);

    private OsuMapStore Store => new(Path.Combine(_root, "maps"), Path.Combine(_root, "skin"));

    private static string Map(string version, int objects) =>
        $"[General]\nAudioFilename: Song.mp3\n[Metadata]\nTitle:t\nVersion:{version}\n[TimingPoints]\n0,500,4,2,1,60,1,0\n[HitObjects]\n"
        + string.Concat(Enumerable.Range(1, objects).Select(i => $"0,0,{i}000,1,0\n"));

    private void Zip(string name, DateTime made, params (string Name, string Text)[] files)
    {
        string path = Path.Combine(_root, "maps", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create))
            foreach ((string entry, string text) in files)
            {
                using Stream to = zip.CreateEntry(entry).Open();
                to.Write(Encoding.UTF8.GetBytes(text));
            }
        File.SetLastWriteTimeUtc(path, made);
    }

    [Test]
    public void TheNewestFilesBiggestDifficultyIsFirst()
    {
        var day = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Zip("old.osz", day, ("a.osu", Map("a", 9)));
        Zip("new.osz", day.AddDays(1), ("easy.osu", Map("easy", 1)), ("hard.osu", Map("hard", 3)));
        File.WriteAllText(Path.Combine(_root, "maps", "broken.osz"), "no zip");
        (var maps, var problems) = Store.List();
        Assert.That(maps.Select(map => map.Key), Is.EqualTo(new[] { "new.osz/hard.osu", "new.osz/easy.osu", "old.osz/a.osu" }));
        Assert.That(problems.Single(), Does.StartWith("broken.osz: "));
    }

    [Test]
    public void OfTwoEntriesWithOneNameTheFirstIsListedAndTheOtherIsAProblem()
    {
        Zip("m.osz", DateTime.UtcNow, ("a.osu", Map("first", 1)), ("a.osu", Map("second", 5)), ("b.osu", Map("b", 3)), ("Song.mp3", "music"));
        (var maps, var problems) = Store.List();
        Assert.That(maps.Select(map => (map.Key, map.Version)), Is.EqualTo(new[] { ("m.osz/b.osu", "b"), ("m.osz/a.osu", "first") }));
        Assert.That(problems.Single(), Does.StartWith("m.osz: a.osu "));
        Assert.That(Store.Open("m.osz/a.osu")!.Map.Objects, Has.Length.EqualTo(1), "the one listed is the one opened");
    }

    [Test]
    public void AnOpenedMapsSongAndSamplesAreFiles()
    {
        Directory.CreateDirectory(Path.Combine(_root, "skin"));
        File.WriteAllText(Path.Combine(_root, "skin", "soft-hitnormal.wav"), "skin");
        Zip("m.osz", DateTime.UtcNow, ("a.osu", Map("a", 1)), ("song.MP3", "music"), ("Soft-Hitnormal.ogg", "own"));
        OsuPlay play = Store.Open("m.osz/a.osu")!;
        Assert.That(File.ReadAllText(play.AudioFile), Is.EqualTo("music"), "a song is found whatever its letters' case");
        Assert.That(play.Map.Sounds.Zip(play.SoundFiles, (sound, file) => (sound.Own, File.ReadAllText(file))), Is.EquivalentTo(new[] { (false, "skin"), (true, "own") }));
    }

    [Test]
    public void ASampleCantBeUnpackedOutsideTheMapsFolder()
    {
        Zip("m.osz", DateTime.UtcNow, ("a.osu", Map("a", 1).Replace("Song.mp3", "../../out.mp3", StringComparison.Ordinal)), ("../../out.mp3", "music"));
        string file = Path.GetFullPath(Store.Open("m.osz/a.osu")!.AudioFile);
        Assert.That(file, Is.EqualTo(Path.Combine(_root, "maps", ".unpacked", "m.osz", "out.mp3")));
    }

    [Test]
    public void AMapThatIsGoneIsNullAndOneWithoutItsSongIsAnError()
    {
        Zip("m.osz", DateTime.UtcNow, ("a.osu", Map("a", 1)));
        Assert.That(Store.Open("gone.osz/a.osu"), Is.Null);
        Assert.That(Store.Open("m.osz/b.osu"), Is.Null);
        Assert.That(() => Store.Open("m.osz/a.osu"), Throws.InstanceOf<InvalidDataException>());
        Assert.That(() => Store.Open("no-difficulty"), Throws.ArgumentException);
    }
}
