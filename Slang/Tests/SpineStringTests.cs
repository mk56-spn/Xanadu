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
        void Frame() { Spell(); }
        void Spell(Entity e, ref Glyph g)
        {
            uint i = min(e.id, StoryLength - 1);
            g.code = (Story[i >> 2] >> ((i & 3) * 8)) & 0xFF;
        }
        """;

    [Test]
    public void ASystemReadingItCompiles() =>
        Assert.That(SpineBackend.CompileFrames([("t/story.xs", Game)]), Is.Not.Null);
}
