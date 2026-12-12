using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>The carry pass's table maps each old kind to the new one of its name, and its fields by name.</summary>
[TestFixture]
public sealed class SpineCarryTableTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Old = """
        component Speck { float2 at; uint gone; }
        component Lost { float x; }
        tag Odd;
        system make each i < 1u { let e = spawn; add Speck(at: float2(1.0, 2.0)) to e; add Lost(x: 1.0) to e; add Odd to e; }
        """;

    private const string New = """
        component Speck { float extra = 7.0; float2 at; }
        tag Fresh;
        tag Odd;
        system make each i < 1u { let e = spawn; add Speck(at: float2(1.0, 2.0)) to e; add Odd to e; add Fresh to e; }
        """;

    [Test]
    public void KindsAndFieldsMapByName()
    {
        SpinePlan from = SpineBackend.Compile([("old.xs", Old)]), to = SpineBackend.Compile([("new.xs", New)]);
        uint[] t = SpineCarryCodegen.Table(from, to, 0x1_0000_0000ul, 0x2_0000_0000ul);
        uint[] Kind(int k) => t[(16 + 4 * k)..(16 + 4 * k + 4)];

        SpineComponentSlot oldSpeck = from.Components.Single(c => c.Name == "Speck"), newSpeck = to.Components.Single(c => c.Name == "Speck");
        uint[] speck = Kind(oldSpeck.Kind);
        Assert.That(speck[0], Is.EqualTo((uint)newSpeck.Kind));
        Assert.That(speck[1], Is.EqualTo(16u), "a column's rows step 16-aligned");
        Assert.That(speck[3], Is.EqualTo(1u), "only `at` lives in both");
        Assert.That(t[(int)speck[2]..((int)speck[2] + 3)], Is.EqualTo(new uint[] { 0, 4, 8 }));

        Assert.That(Kind(from.Components.Single(c => c.Name == "Lost").Kind)[0], Is.EqualTo(uint.MaxValue));
        Assert.That(Kind(from.Tags.Single(g => g.Name == "Odd").Kind)[0], Is.EqualTo((uint)to.Tags.Single(g => g.Name == "Odd").Kind));
        Assert.That(t[0..4], Is.EqualTo(new uint[] { 0, 1, 0, 2 }), "the old world's and meta's addresses");
    }
}
