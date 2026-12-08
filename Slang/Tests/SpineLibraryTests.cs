using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// The shader library on the Spine (Docs/xslang/spine.md §8.1): every module that reaches none of the old stage, its
/// store or its passes imports into a plan, and a look reads the pixel and the clock through <c>xanadu.pixel</c>.
/// </summary>
[TestFixture]
public sealed class SpineLibraryTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private static readonly string[] OldParadigm = ["xanadu.stage", "xanadu.store", "xanadu.sort", "xanadu.bvh", "xanadu.text"];

    /// <summary>Every <c>xanadu.*</c> module, by its dotted name.</summary>
    private static IEnumerable<string> Modules() =>
        Directory.EnumerateFiles(System.IO.Path.Combine(ShippedLibrary.Path, "xanadu"), "*.slang")
            .Select(f => "xanadu." + System.IO.Path.GetFileNameWithoutExtension(f))
            .Order(StringComparer.Ordinal);

    [TestCaseSource(nameof(Modules))]
    public void AModuleImportsUnlessItReachesTheOldStage(string module)
    {
        string src = $$"""
            import {{module}};
            component Swatch { float4 colour; }
            system tint each entity e (inout Swatch s) { s.colour.a = saturate(s.colour.a + time * 0.0); }
            """;

        string? old = Reached(module).FirstOrDefault(OldParadigm.Contains);
        if (old is not null)
        {
            Assert.That(() => SpineBackend.Compile([("swatch.xs", src)]),
                Throws.InvalidOperationException.With.Message.Contains(old));
            return;
        }

        SpinePlan plan = SpineBackend.Compile([("swatch.xs", src)]);
        Assert.That(plan.Doll1Steps.Single().Shader.Spirv.Length, Is.GreaterThan(20));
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

    /// <summary>The modules a library module reaches through its imports, itself included.</summary>
    private static HashSet<string> Reached(string module)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>([module]);
        while (queue.Count > 0)
        {
            string m = queue.Dequeue();
            if (!seen.Add(m))
                continue;
            string file = System.IO.Path.Combine(ShippedLibrary.Path, m.Replace('.', System.IO.Path.DirectorySeparatorChar) + ".slang");
            if (!File.Exists(file))
                continue;
            foreach (string line in File.ReadLines(file))
            {
                string t = line.Trim();
                if (t.StartsWith("__exported ", StringComparison.Ordinal))
                    t = t["__exported ".Length..].TrimStart();
                if (t.StartsWith("import ", StringComparison.Ordinal) && t.EndsWith(';'))
                    queue.Enqueue(t[7..^1].Trim());
            }
        }
        return seen;
    }
}
