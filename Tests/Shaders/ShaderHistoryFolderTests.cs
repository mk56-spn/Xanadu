using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang;
using Xanadu.Storage.Shaders;

namespace Xanadu.Tests.Shaders;

/// <summary>Local history: a copy per save that changed a file, newest first, the oldest dropped past the cap.</summary>
[TestFixture]
public sealed class ShaderHistoryFolderTests
{
    private const string Stack = "Assets/Shaders/Misc/glow";

    private string _root = "";
    private DateTime _now;

    [SetUp]
    public void MakeRoot()
    {
        _root = Path.Combine(Path.GetTempPath(), "xanadu-history-" + Guid.NewGuid().ToString("N"));
        _now = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);
    }

    [TearDown]
    public void DropRoot()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private ShaderHistoryFolder Folder() => new(_root, () => _now = _now.AddSeconds(1));

    [Test]
    public void EachSaveThatChangesAFileKeepsACopyNewestFirst()
    {
        ShaderHistoryFolder history = Folder();
        history.Keep(Stack, [new StackFile("main.slang", "one"), new StackFile("parts/a.slang", "a")]);
        history.Keep(Stack, [new StackFile("main.slang", "two"), new StackFile("parts/a.slang", "a")]);
        history.Keep(Stack, [new StackFile("main.slang", "two")]);

        var versions = history.Versions(Stack, "main.slang");
        Assert.That(versions.Select(history.Read), Is.EqualTo(new[] { "two", "one" }));
        Assert.That(versions[0].Saved, Is.GreaterThan(versions[1].Saved));
        Assert.That(versions[0].Saved.Kind, Is.EqualTo(DateTimeKind.Utc));
        // A file in a folder of the stack keeps its own copies; unchanged, it kept just the one.
        Assert.That(history.Versions(Stack, "parts/a.slang"), Has.Count.EqualTo(1));
        Assert.That(history.Versions(Stack, "other.slang"), Is.Empty);
    }

    [Test]
    public void OnlyTheNewestCopiesAreKept()
    {
        ShaderHistoryFolder history = Folder();
        for (int i = 0; i < ShaderHistoryFolder.Kept + 5; i++)
            history.Keep(Stack, [new StackFile("main.slang", $"save {i}")]);

        var versions = history.Versions(Stack, "main.slang");
        Assert.That(versions, Has.Count.EqualTo(ShaderHistoryFolder.Kept));
        Assert.That(history.Read(versions[0]), Is.EqualTo($"save {ShaderHistoryFolder.Kept + 4}"));
        Assert.That(history.Read(versions[^1]), Is.EqualTo("save 5"));
    }

    [Test]
    public void ACopyNamedOutsideItsFolderIsNotRead()
    {
        ShaderHistoryFolder history = Folder();
        history.Keep(Stack, [new StackFile("main.slang", "one")]);
        FileVersion kept = history.Versions(Stack, "main.slang")[0];
        Assert.That(history.Read(kept with { Id = "../../x.slang" }), Is.Null);
    }
}
