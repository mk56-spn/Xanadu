using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary><see cref="ShaderData.AssetWords"/>: an asset's bytes padded to whole words, and too big a file refused.</summary>
[TestFixture]
public sealed class ShaderAssetWordsTests
{
    [Test]
    public void PadsToWholeWords()
    {
        byte[] words = ShaderData.AssetWords("font", "Fonts/a.ttf", [1, 2, 3, 4, 5], 16);
        Assert.That(words, Is.EqualTo(new byte[] { 1, 2, 3, 4, 5, 0, 0, 0 }));
    }

    [Test]
    public void KeepsWholeWordsAsTheyAre()
    {
        byte[] file = [1, 2, 3, 4];
        Assert.That(ShaderData.AssetWords("font", "Fonts/a.ttf", file, 4), Is.SameAs(file));
    }

    [Test]
    public void RefusesAFileLargerThanThePool()
    {
        var error = Assert.Throws<InvalidOperationException>(() => ShaderData.AssetWords("font", "Fonts/a.ttf", new byte[5], 4));
        Assert.That(error!.Message, Does.Contain("font").And.Contain("Fonts/a.ttf").And.Contain("5 bytes").And.Contain("holds 4"));
    }
}
