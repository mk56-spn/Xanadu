using System.Linq;
using NUnit.Framework;
using Xanadu.Serialisation.Scenes;

namespace Xanadu.Tests.Scenes;

/// <summary>Scene files (<c>.xscene</c>): entities, their fields by name and type, tags, relations and tree links written are read back; the entity offset table is exact; a lying or truncated file is refused with what is wrong.</summary>
[TestFixture]
public sealed class SceneBinaryTests
{
    private static SceneDocument Sample() => new(7u,
    [
        new SceneEntity(0u, 0u,
            [new SceneComponentData("Health", [new SceneFieldData("hp", "int", [42u]), new SceneFieldData("pos", "float2", [1u, 2u])])],
            ["Marked"],
            [new SceneRelationData("Aim", [new SceneFieldData("target", "Entity", [2u]), new SceneFieldData("mark", "uint", [9u])])]),
        new SceneEntity(1u, 0u,
            [new SceneComponentData("Health", [new SceneFieldData("hp", "int", [7u]), new SceneFieldData("pos", "float2", [3u, 4u])])],
            [],
            []),
    ]);

    [Test]
    public void DocumentRoundTrip()
    {
        byte[] bytes = SceneBinary.Write(Sample());
        SceneDocument read = SceneBinary.Read(bytes);
        Assert.That(read.SceneId, Is.EqualTo(7u));
        Assert.That(read.Entities, Has.Count.EqualTo(2));
        Assert.That(read.Entities[0].ParentLocal, Is.EqualTo(0u));
        Assert.That(read.Entities[1].ParentLocal, Is.EqualTo(1u));
        SceneFieldData pos = read.Entities[0].Components[0].Fields[1];
        Assert.That((pos.Name, pos.Type, pos.Words), Is.EqualTo(("pos", "float2", new uint[] { 1u, 2u })));
        Assert.That(read.Entities[0].Tags, Is.EqualTo(new[] { "Marked" }));
        SceneFieldData target = read.Entities[0].Relations[0].Fields[0];
        Assert.That((target.Name, target.Type, target.Words), Is.EqualTo(("target", "Entity", new uint[] { 2u })));
        Assert.That(SceneBinary.ReadWords(SceneBinary.ToWords(bytes)).Entities, Has.Count.EqualTo(2));
    }

    [Test]
    public void HeaderAndOffsetTableAreExact()
    {
        uint[] words = SceneBinary.ToWords(SceneBinary.Write(Sample()));
        Assert.That(words[0], Is.EqualTo(SceneBinary.Magic));
        Assert.That(words[1], Is.EqualTo(SceneBinary.Version));
        Assert.That(words[2], Is.EqualTo((uint)words.Length));
        Assert.That(words[3], Is.EqualTo(2u));
        Assert.That(words[5], Is.EqualTo(SceneBinary.HeaderWords + 3u));
        int at = SceneBinary.HeaderWords;
        Assert.That(words[at], Is.EqualTo(words[5]));
        Assert.That(words[at + 1], Is.GreaterThan(words[at]));
        Assert.That(words[at + 2], Is.EqualTo((uint)words.Length));
        Assert.That(SceneBinary.ToBytes(words), Is.EqualTo(SceneBinary.Write(Sample())));
    }

    [Test]
    public void AnUnknownFieldTypeIsKeptByItsWordCount()
    {
        SceneDocument doc = new(3u,
        [
            new SceneEntity(0u, 0u, [new SceneComponentData("Thing", [new SceneFieldData("v", "double2", [1u, 2u, 3u, 4u])])], [], []),
        ]);
        byte[] bytes = SceneBinary.Write(doc);
        SceneFieldData field = SceneBinary.Read(bytes).Entities[0].Components[0].Fields[0];
        Assert.That((field.Name, field.Type, field.Words), Is.EqualTo(("v", "double2", new uint[] { 1u, 2u, 3u, 4u })));
        Assert.That(SceneBinary.TryWordCount("double2", out _), Is.False);
    }

    [Test]
    public void BadFilesAreRefusedNamingWhatIsWrong()
    {
        byte[] good = SceneBinary.Write(Sample());
        Assert.That(() => SceneBinary.Read(good[..^4]), Throws.InstanceOf<SceneFormatException>().With.Message.Contains("truncated"));
        byte[] badMagic = [.. good];
        badMagic[0] = (byte)'Y';
        Assert.That(() => SceneBinary.Read(badMagic), Throws.InstanceOf<SceneFormatException>().With.Message.Contains("XSCN"));
        byte[] badVersion = [.. good];
        badVersion[4] = 9;
        Assert.That(() => SceneBinary.Read(badVersion), Throws.InstanceOf<SceneFormatException>().With.Message.Contains("version 9"));
        Assert.That(() => SceneBinary.ToWords([1, 2, 3]), Throws.InstanceOf<SceneFormatException>());
        Assert.That(() => SceneBinary.WordCount("float9"), Throws.InstanceOf<SceneFormatException>());
    }

    [Test]
    public void ALyingOffsetTableIsRefused()
    {
        uint[] words = SceneBinary.ToWords(SceneBinary.Write(Sample()));
        int offsetsAt = SceneBinary.HeaderWords;
        uint[] backwards = [.. words];
        backwards[offsetsAt + 2] = backwards[offsetsAt + 1] - 1;
        Assert.That(() => SceneBinary.ReadWords(backwards), Throws.InstanceOf<SceneFormatException>().With.Message.Contains("ends before it starts"));
        uint[] shortEnd = [.. words];
        shortEnd[offsetsAt + 2] -= 1;
        Assert.That(() => SceneBinary.ReadWords(shortEnd), Throws.InstanceOf<SceneFormatException>().With.Message.Contains("last entity ends"));
        uint[] badStart = [.. words];
        badStart[5] += 1;
        Assert.That(() => SceneBinary.ReadWords(badStart), Throws.InstanceOf<SceneFormatException>().With.Message.Contains("records start"));
    }

    [Test]
    public void AFieldOfTheWrongLengthIsRefused()
    {
        SceneDocument bad = new(1u, [new SceneEntity(0u, 0u, [new SceneComponentData("Bad", [new SceneFieldData("v", "float3", [1u, 2u])])], [], [])]);
        Assert.That(() => SceneBinary.Write(bad), Throws.InstanceOf<SceneFormatException>());
    }

    [Test]
    public void ALinkPastTheSceneIsRefused()
    {
        SceneDocument bad = new(1u, [new SceneEntity(0u, 0u, [new SceneComponentData("Link", [new SceneFieldData("to", "Entity", [2u])])], [], [])]);
        Assert.That(() => SceneBinary.Read(SceneBinary.Write(bad)), Throws.InstanceOf<SceneFormatException>().With.Message.Contains("local id 2"));
    }

    [Test]
    public void AnEmptySceneRoundTrips()
    {
        SceneDocument empty = new(5u, []);
        SceneDocument read = SceneBinary.Read(SceneBinary.Write(empty));
        Assert.That((read.SceneId, read.Entities.Count), Is.EqualTo((5u, 0)));
    }
}
