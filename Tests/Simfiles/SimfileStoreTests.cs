using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Serialisation.Simfiles;
using Xanadu.Storage.Simfiles;

namespace Xanadu.Tests.Simfiles;

/// <summary>The songs folder, in StepMania's pack/song layout: what it lists, and what a listed chart opens as.</summary>
[TestFixture]
public sealed class SimfileStoreTests
{
    private const string Sm = "#TITLE:{0};#MUSIC:Song.OGG;#BPMS:0=120;#NOTES:dance-single::Easy:4:0:1001;";

    private string _root = "";

    [SetUp]
    public void MakeRoot() => _root = Path.Combine(Path.GetTempPath(), "xanadu-packs-" + Guid.NewGuid().ToString("N"));

    [TearDown]
    public void DropRoot()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private void Write(string path, string text = "")
    {
        string full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    [Test]
    public void SongsAreListedByPackThenTitle()
    {
        Write("B pack/one/a.sm", string.Format(Sm, "Zed"));
        Write("B pack/one/song.ogg");
        Write("B pack/two/a.sm", string.Format(Sm, "alpha"));
        Write("B pack/two/other.mp3");
        Write("A pack/three/a.sm", string.Format(Sm, ""));
        Write("A pack/three/song.ogg");
        Write("A pack/not a song/readme.txt");
        Write("A pack/silent/a.sm", string.Format(Sm, "Silent"));

        var (songs, problems) = new SimfileStore(_root).List();
        // A song with no title goes by its folder.
        Assert.That(songs.Select(song => (song.Key, song.Title)), Is.EqualTo(new[]
        {
            ("A pack/three", "three"), ("B pack/two", "alpha"), ("B pack/one", "Zed"),
        }));
        Assert.That(songs[0].Pack, Is.EqualTo("A pack"));
        Assert.That(songs[0].Charts, Is.EqualTo(new[] { new SimSongChart(SimDifficulty.Easy, 4, "") }));
        Assert.That(problems, Is.EqualTo(new[] { "A pack/silent: no music file" }));
    }

    [Test]
    public void AListedChartOpensWithItsMusicTimingAndNotes()
    {
        Write("p/s/a.sm", string.Format(Sm, "Old"));
        Write("p/s/a.ssc", "#TITLE:New;#MUSIC:Song.OGG;#BPMS:0=90;#NOTEDATA:;#STEPSTYPE:dance-single;#NOTES:0110;");
        Write("p/s/intro.ogg");
        Write("p/s/song.ogg");

        var store = new SimfileStore(_root);
        Assert.That(store.List().Songs.Single().Title, Is.EqualTo("New"), "the .ssc is read, not the .sm");
        SimSongPlay play = store.Open("p/s", 0)!;
        Assert.That(Path.GetFileName(play.AudioFile), Is.EqualTo("song.ogg"));
        Assert.That(play.Timing.Segments[0].Value, Is.EqualTo(90));
        Assert.That(play.Notes.Select(note => note.Lane), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(store.Open("p/s", 1), Is.Null);
        Assert.That(store.Open("p/gone", 0), Is.Null);
    }

    [Test]
    public void AKeyOutsideTheFolderIsRefused() =>
        Assert.That(() => new SimfileStore(_root).Open("../elsewhere", 0), Throws.ArgumentException);

    [Test]
    public void NoFolderIsNoSongs() => Assert.That(new SimfileStore(_root).List().Songs, Is.Empty);
}
