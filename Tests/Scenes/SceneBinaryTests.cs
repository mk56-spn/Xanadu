using System.Linq;
using NUnit.Framework;
using Xanadu.Serialisation.Scenes;

namespace Xanadu.Tests.Scenes;

/// <summary>Scene files (<c>.xscene</c>): entities, their fields by name and type, tags, relations and tree links written are read back; a lying file is refused.</summary>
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
    }

    [Test]
    public void WordsAreTheBytes()
    {
        byte[] bytes = SceneBinary.Write(Sample());
        uint[] words = SceneBinary.ToWords(bytes);
        Assert.That(words[0], Is.EqualTo(SceneBinary.Magic));
        Assert.That(words[2], Is.EqualTo((uint)words.Length));
        Assert.That(SceneBinary.ToBytes(words), Is.EqualTo(bytes));
    }

    [Test]
    public void BadFilesAreRefused()
    {
        byte[] good = SceneBinary.Write(Sample());
        Assert.That(() => SceneBinary.Read(good[..^4]), Throws.InstanceOf<SceneFormatException>());
        byte[] badMagic = [.. good];
        badMagic[0] = (byte)'Y';
        Assert.That(() => SceneBinary.Read(badMagic), Throws.InstanceOf<SceneFormatException>());
        byte[] badVersion = [.. good];
        badVersion[4] = 9;
        Assert.That(() => SceneBinary.Read(badVersion), Throws.InstanceOf<SceneFormatException>());
        Assert.That(() => SceneBinary.ToWords([1, 2, 3]), Throws.InstanceOf<SceneFormatException>());
        Assert.That(() => SceneBinary.WordCount("float9"), Throws.InstanceOf<SceneFormatException>());
    }

    [Test]
    public void AFieldOfTheWrongLengthIsRefused()
    {
        SceneDocument bad = new(1u, [new SceneEntity(0u, 0u, [new SceneComponentData("Bad", [new SceneFieldData("v", "float3", [1u, 2u])])], [], [])]);
        Assert.That(() => SceneBinary.Write(bad), Throws.InstanceOf<SceneFormatException>());
    }
}
