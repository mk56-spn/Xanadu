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
            void Frame() { Tint(); }
            void Tint(ref Swatch s) { s.colour.a = saturate(s.colour.a + time * 0.0); }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("swatch.xs", src)]);
        Assert.That(plan.OwnSteps().Single().Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [TestCase("xanadu.stage", "xanadu.stage")]
    [TestCase("xanadu", "xanadu.stage")]
    public void AModuleReachingTheOldStageIsRefused(string module, string expectedOld)
    {
        string src = $$"""
            import {{module}};
            component Swatch { float4 colour; }
            void Frame() { Tint(); }
            void Tint(ref Swatch s) { s.colour.a = saturate(s.colour.a + time * 0.0); }
            """;

        Assert.That(() => SpineBackend.CompileFrames([("swatch.xs", src)]),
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

            void Frame() { }
            colour BadgeLook(in Badge b, Pixel px)
            {
                ItemInput i = itemInput(px, b.tint, 2.0);
                colour c = colours.transparent;
                c.paint(Radial(i.canvas.size * 0.8), b.tint.withAlpha(b.glow * (0.5 + 0.5 * sin(time))));
                c.paint(Box(i.canvas.size * 0.5, i.pixels(4)), b.tint);
                c.paint(Circle(i.canvas.size.y * 0.2).stroked(2), colours.white.withAlpha(noise.fbm(i.uv * 8.0, 3)));
                return c * i.colour;
            }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("badge.xs", src)]);

        Assert.That(plan.Shaders.Fragments.Single().Shader.Spirv.Length, Is.GreaterThan(20));
    }
}
