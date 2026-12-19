using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>A <c>uniform colour</c>, or a value marked <c>[Colour]</c>, reflects as a colour, for the editors' colour picker.</summary>
public sealed class ColourUniformTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    [Test]
    public void ColourValuesAreSeparatedFromPlainOnes()
    {
        ShaderParam[] values = SlangShaders.CompileEffectBody("colours", """
            import xanadu;
            [Default(colours.gold)] uniform colour tint;
            [Colour] [Default(1, 0.5, 0)] uniform float3 rim;
            [Default(1, 2, 3, 4)] uniform float4 plain;
            float4 shade(Canvas canvas) { return tint + float4(rim, 0) + plain; }
            """).Params;

        Assert.That(values.Where(value => value.Colour).Select(value => value.Name), Is.EquivalentTo(new[] { "tint", "rim" }));
    }
}
