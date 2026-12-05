using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A block's library schedule lent a system of the stack (<c>motif.rebuild(make);</c>), and a meshlet launched over a
/// block's rows (<c>launch row t in tiles</c>), through the compile.
/// </summary>
[TestFixture]
public sealed class XsLentTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("xs", ShaderStack.Compose("xs", [new StackFile("graph.xs", source)]));

    private const string Tiled = """
        import xanadu;

        [Cached] block Motif motif[4];
        block Tiles tiles[4096];

        const uint PLACES = 64 * 64 * 12;   // tiling.PLACES
        Framing framing() { return Framing(float2(0), 0, 90); }

        system make each k < 2 writes motif
        {
            if (k == 0) motif.fill(paths.Star(6, 0.4, 0.5), Piece(0));
            if (k == 1) motif.stroke(paths.Star(6, 0.4, 0.5), 0.04, Piece(1, 1));
        }

        system place each i < PLACES reads motif writes tiles
        {
            tiles.place(i, Symmetry.of(symmetry.P6M), motif, Warp().domain(framing(), float2(960, 540)));
        }

        motif.rebuild(make);
        tiles.lay(place);

        system shown launch row at in tiles each meshlet m (126 corners, 42 triangles) counts motif.counts(at.page) reads motif, tiles
        {
            m = motif.placed(m, at, Warp(), framing());
            raster m

            each fragment ItemInput f
            {
                merge float4(f.uv, 0, 1) into frame;
            }
        }
        """;

    private static string[] Names(StackBuild plan) => [.. Flat(plan.Schedule).Select(step => step switch
    {
        BuildDraw draw => plan.Passes[draw.Pass].Name,
        BuildCall call => plan.Passes[call.Pass].Name,
        _ => "",
    })];

    private static System.Collections.Generic.IEnumerable<BuildStep> Flat(System.Collections.Generic.IEnumerable<BuildStep> steps) =>
        steps.SelectMany(step => step is BuildInline inline ? Flat(inline.Body) : [step]);

    [Test]
    public void ALentSystemRunsInsideTheSchedule()
    {
        string[] order = Names(Compile(Tiled).Build!.Shape);
        Assert.That(order.Where(name => name.Length > 0), Is.EqualTo(new[] { "restart", "make", "bounds", "begin", "place", "shown" }));
    }

    [Test]
    public void AMeshletOverABlocksRowsTakesItsCopiesFromIt()
    {
        StackBuild plan = Compile(Tiled).Build!.Shape;
        BuildPass shown = plan.Passes.Single(pass => pass.Name == "shown");
        Assert.That(shown.CopiesName, Is.EqualTo("tiles"));
    }

    [Test]
    public void ASystemLentTwiceIsRefused() =>
        Assert.That(() => Compile(Tiled.Replace("tiles.lay(place);", "tiles.lay(place);\nmotif.rebuild(make);")),
            Throws.InvalidOperationException.With.Message.Contains("lent to two block runs"));
}
