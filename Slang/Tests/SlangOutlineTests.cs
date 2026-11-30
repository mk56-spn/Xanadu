using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>The outline finds what a file declares at its top, where each name is and the lines each spans.</summary>
[TestFixture]
public sealed class SlangOutlineTests
{
    private const string Code = """
        import xanadu;
        static const uint CELLS = 64; // a comment { with a brace
        [Size(CELLS)] List<uint> steps;
        Stored<Rounds> book;
        struct Rounds
        {
            uint ring[2];
        };

        /// From one thread.
        [Pass(1, groups: 1)]
        void seed(uint i)
        {
            steps[0] = 0;
        }

        float4 shade(ItemInput i) : SV_Target { return 1; }
        """;

    [Test]
    public void FindsEveryTopDeclarationInOrder() =>
        Assert.That(SlangOutline.Find(Code).Select(entry => entry.Name), Is.EqualTo(new[] { "CELLS", "steps", "book", "Rounds", "seed", "shade" }));

    [Test]
    public void APassSpansItsAttributeToItsClosingBrace()
    {
        OutlineEntry seed = SlangOutline.Find(Code).Single(entry => entry.Name == "seed");
        Assert.That((seed.Line, seed.Column, seed.FirstLine, seed.LastLine), Is.EqualTo((11, 5, 10, 14)));
    }

    [Test]
    public void TheLineInsideABodyIsItsFunctions()
    {
        var outline = SlangOutline.Find(Code);
        Assert.That(SlangOutline.At(outline, 13)?.Name, Is.EqualTo("seed"));
        Assert.That(SlangOutline.At(outline, 2)?.Name, Is.EqualTo("steps"));
        Assert.That(SlangOutline.At(outline, 15), Is.Null);
    }
}
