using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang;
using Xanadu.Storage.Shaders;

namespace Xanadu.Tests.Shaders;

/// <summary>The journal of unsaved edits: what is written is read back, and each write replaces the whole of it.</summary>
[TestFixture]
public sealed class ShaderJournalFolderTests
{
    private string _root = "";

    [SetUp]
    public void MakeRoot() => _root = Path.Combine(Path.GetTempPath(), "xanadu-journal-" + Guid.NewGuid().ToString("N"));

    [TearDown]
    public void DropRoot()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Test]
    public void StacksWrittenAreReadBackWithTheirFoldersInTheirNames()
    {
        var journal = new ShaderJournalFolder(_root);
        journal.Write([
            new JournalledStack("Assets/Shaders/Spine/game/swarm/play", [new StackFile("game/swarm/play.xs", "a"), new StackFile("game/swarm/ship.xs", "b")]),
            new JournalledStack("Assets/Shaders/Misc/glow", [new StackFile("main.slang", "c")]),
        ]);

        var read = journal.Read();
        Assert.That(read.Select(stack => stack.Stack), Is.EqualTo(new[] { "Assets/Shaders/Misc/glow", "Assets/Shaders/Spine/game/swarm/play" }));
        Assert.That(read[1].Files, Is.EqualTo(new[] { new StackFile("game/swarm/play.xs", "a"), new StackFile("game/swarm/ship.xs", "b") }));
    }

    [Test]
    public void AWriteDropsStacksAndFilesNoLongerEdited()
    {
        var journal = new ShaderJournalFolder(_root);
        journal.Write([
            new JournalledStack("a", [new StackFile("one.xs", "1"), new StackFile("two.xs", "2")]),
            new JournalledStack("b", [new StackFile("main.slang", "b")]),
        ]);
        journal.Write([new JournalledStack("a", [new StackFile("one.xs", "1!")])]);

        var read = journal.Read();
        Assert.That(read, Has.Count.EqualTo(1));
        Assert.That(read[0].Files, Is.EqualTo(new[] { new StackFile("one.xs", "1!") }));

        journal.Write([]);
        Assert.That(journal.Read(), Is.Empty);
    }

    [Test]
    public void NoJournalReadsAsNone() => Assert.That(new ShaderJournalFolder(_root).Read(), Is.Empty);
}
