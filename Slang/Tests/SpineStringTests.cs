using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>A <c>string</c> lowers to a packed <c>uint</c> array and its length, which a system reads as Slang.</summary>
[TestFixture]
public sealed class SpineStringTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Game = """
        module t.story;
        string Story = "one; \"two\"\n"
                       "three\x21";
        component Glyph { uint code; }
        system spell
            each entity e (inout Glyph g)
        {
            uint i = min(e.id, StoryLength - 1u);
            g.code = (Story[i >> 2] >> ((i & 3u) * 8u)) & 0xFFu;
        }
        """;

    [Test]
    public void ASystemReadingItCompiles() =>
        Assert.That(SpineBackend.Compile([("t/story.xs", Game)]), Is.Not.Null);
}
