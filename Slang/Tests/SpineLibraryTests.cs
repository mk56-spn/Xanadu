using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// The shader library on the Spine: clean modules import into a plan, old-stage modules are refused,
/// and a look reads the pixel and the clock through <c>xanadu.pixel</c>.
/// </summary>
[TestFixture]
public sealed class SpineLibraryTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void ACleanLibraryModuleImports()
    {
        const string src = """
            import xanadu.math;
            component Swatch { float4 colour; }
            system tint each entity e (inout Swatch s) { s.colour.a = saturate(s.colour.a + time * 0.0); }
            """;

        SpinePlan plan = SpineBackend.Compile([("swatch.xs", src)]);
        Assert.That(plan.OwnSteps().Single().Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [TestCase("xanadu.stage", "xanadu.stage")]
    [TestCase("xanadu", "xanadu.stage")]
    public void AModuleReachingTheOldStageIsRefused(string module, string expectedOld)
    {
        string src = $$"""
            import {{module}};
            component Swatch { float4 colour; }
            system tint each entity e (inout Swatch s) { s.colour.a = saturate(s.colour.a + time * 0.0); }
            """;

        Assert.That(() => SpineBackend.Compile([("swatch.xs", src)]),
            Throws.InvalidOperationException.With.Message.Contains(expectedOld));
    }

    [Test]
    public void ALookPaintsLibraryShapesAtItsPixel()
    {
        const string src = """
            import xanadu.math;
            import xanadu.colour;
            import xanadu.colours;
            import xanadu.shape;
            import xanadu.prims;
            import xanadu.gradient;
            import xanadu.noise;
            import xanadu.paint;
            component Badge { float4 tint; float glow; }

            system badge_look each fragment px of entity e (in Badge b)
            {
                ItemInput i = itemInput(px, b.tint, 2.0);
                colour c = colours.transparent;
                c.paint(Radial(i.canvas.size * 0.8), b.tint.withAlpha(b.glow * (0.5 + 0.5 * sin(time))));
                c.paint(Box(i.canvas.size * 0.5, i.pixels(4)), b.tint);
                c.paint(Circle(i.canvas.size.y * 0.2).stroked(2), colours.white.withAlpha(noise.fbm(i.uv * 8.0, 3)));
                merge c * i.colour into e.target with blend mix;
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("badge.xs", src)]);

        Assert.That(plan.Shaders.Fragments.Single().Shader.Spirv.Length, Is.GreaterThan(20));
    }
}
