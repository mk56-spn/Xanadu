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
        void Frame() { Make(); }
        void Make() { cmd.Spawn(Speck(float2(1.0, 2.0), 0), Lost(1.0), Odd); }
        """;

    private const string New = """
        component Speck { float extra = 7.0; float2 at; }
        tag Fresh;
        tag Odd;
        void Frame() { Make(); }
        void Make() { cmd.Spawn(Speck(at: float2(1.0, 2.0)), Odd, Fresh); }
        """;

    [Test]
    public void KindsAndFieldsMapByName()
    {
        SpinePlan from = SpineBackend.CompileFrames([("old.xs", Old)]), to = SpineBackend.CompileFrames([("new.xs", New)]);
        uint[] t = SpineCarryCodegen.Table(from, to, new SpineCarryCodegen.From(0x1_0000_0000ul, 0x2_0000_0000ul, 0x3_0000_0000ul, 0x4_0000_0000ul, 64));
        uint[] Kind(int k) => t[(SpineCarryCodegen.HeaderWords + SpineCarryCodegen.KindWords * k)..(SpineCarryCodegen.HeaderWords + SpineCarryCodegen.KindWords * k + SpineCarryCodegen.KindWords)];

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

    private const string Dynamic = """
        struct Bar { float4 box; };
        component Look { float soft; }
        void Frame() { Fill(); }
        void Fill(Entity e, in Look l)
        {
            FrameSlice<Bar> rows = frameArena.alloc<Bar>(1u);
            Bar b = { float4(1.0, 2.0, 3.0, 4.0) };
            rows[0] = b;
            cmd.Add(e, DynamicMesh(rows));
        }
        """;

    [Test]
    public void DynamicMeshBasesAreMappedAndRebased()
    {
        SpinePlan a = SpineBackend.CompileFrames([("a.xs", Dynamic)]), b = SpineBackend.CompileFrames([("b.xs", Dynamic)]);
        SpineComponentSlot oldDyn = a.Components.Single(c => c.Name == "DynamicMesh"), newDyn = b.Components.Single(c => c.Name == "DynamicMesh");
        uint[] t = SpineCarryCodegen.Table(a, b, default, [new SpineCarryCodegen.Mapped(0x1000UL, 0x100UL, 0x9000UL)]);

        Assert.That(t[SpineCarryCodegen.Mode], Is.EqualTo(0u));
        Assert.That(t[SpineCarryCodegen.OldDynKind], Is.EqualTo((uint)oldDyn.Kind));
        Assert.That(t[SpineCarryCodegen.NewDynKind], Is.EqualTo((uint)newDyn.Kind));
        Assert.That(t[SpineCarryCodegen.OldDynBase], Is.EqualTo((uint)oldDyn.Fields["base"].Offset));
        Assert.That(t[SpineCarryCodegen.OldDynCount], Is.EqualTo((uint)oldDyn.Fields["count"].Offset));
        Assert.That(t[SpineCarryCodegen.NewDynBase], Is.EqualTo((uint)newDyn.Fields["base"].Offset));
        Assert.That(t[SpineCarryCodegen.NewDynCount], Is.EqualTo((uint)newDyn.Fields["count"].Offset));
        Assert.That(t[SpineCarryCodegen.NewDynStride], Is.EqualTo(16u));
        Assert.That(t[SpineCarryCodegen.MapCount], Is.EqualTo(1u));
        int at = (int)t[SpineCarryCodegen.MapOffset];
        Assert.That(t[at..(at + SpineCarryCodegen.MapWords)], Is.EqualTo(new uint[] { 0x1000, 0, 0x100, 0, 0x9000, 0 }));

        uint[] r = SpineCarryCodegen.Table(a, a, default, [new SpineCarryCodegen.Mapped(0x1000UL, 0x100UL, 0x9000UL)], rebaseOnly: true);
        Assert.That(r[SpineCarryCodegen.Mode], Is.EqualTo(1u));
        Assert.That(r[SpineCarryCodegen.NewIds], Is.EqualTo((uint)a.World.Ids));
        Assert.That(r[SpineCarryCodegen.NewDynKind], Is.EqualTo((uint)oldDyn.Kind));
    }
}
