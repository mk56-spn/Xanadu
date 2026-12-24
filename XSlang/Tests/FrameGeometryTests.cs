using NUnit.Framework;
using XSlang.Compiler;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>Geometry, and what it is lowered to (Docs/xslang/frame-lists.md §5.1).</summary>
public sealed class FrameGeometryTests
{
    private const string World = """
        component Radius { float radius; }
        component Cuts { uint2 cells; }
        tag Round;
        struct BarRow { float2 at; };
        singleton Theme { uint n; }

        """;

    /// <summary>What <c>[Grid]</c>'s mesh shader calls, by name only.</summary>
    private const string Mesh = "module engine.mesh; public uint gridTiles(uint2 cells) { return 1; }";

    private static SpineIr Ir(string source)
    {
        CompileResult result = FrameCompiler.CompileFrontEnd([("m.xs", "using engine.mesh;\n" + World + source), ("mesh.xs", Mesh)], []);
        Assert.That(result.Problems.Select(p => p.Message), Is.Empty);
        return result.Ir!;
    }

    private static void Refuses(string source, string words) =>
        Assert.That(FrameProgramTests.Read(World + source).Problems.Select(p => p.Problem), Has.Some.Contains(words), $"no problem says '{words}'");

    [Test]
    public void AMeshletIsASystemOverWhatItTakes()
    {
        SpineGeometrySystem place = Ir("[Meshlet(81, 128, tiles(c) + Theme.n)] void Place(Meshlet m, in Cuts c, Radius, Round)\n{ m.setCounts(3, Theme.n); }\nuint tiles(Cuts c) { return c.cells.x; }")
            .GeometrySystems.Single();
        Assert.That((place.Name, place.Meshlet.Corners, place.Meshlet.Triangles, place.Meshlet.Parts), Is.EqualTo(("Place", "81", "128", "tiles(c) + _spineSingle_Theme[0].n")));
        Assert.That(place.Meshlet.Columns!.Select(c => c.Type), Is.EqualTo(new[] { "Cuts", "Radius" }));
        Assert.That(place.Meshlet.With, Is.EqualTo(new[] { "Round" }));
        Assert.That(place.BodyText, Does.Contain("m.setCounts(3, _spineSingle_Theme[0].n)"));
        Assert.That(place.BodyLine, Is.EqualTo(8));
    }

    [Test]
    public void ACornerIsPlacedByAFunctionOfItsOwn()
    {
        SpineIr ir = Ir("[Corners(3)] void Place(Corner c, BarRow bar, in Radius r, Round) { if (r.radius == 0) return; c.place(bar.at, bar.at, bar.at, bar.at); }");
        SpineCornerSystem place = ir.CornerSystems.Single();
        Assert.That((place.Corner.Count, place.Corner.PrimitiveType, place.Corner.Primitive), Is.EqualTo(("3", "BarRow", "bar")));
        Assert.That(place.Corner.With, Is.EqualTo(new[] { "Round" }));
        Assert.That(place.BodyText, Is.EqualTo("_spineShape_Place(_e, c, bar, r);"));
        Assert.That(ir.Helpers.Single(h => h.Name == "_spineShape_Place").Text, Does.StartWith("void _spineShape_Place(Entity _e, inout SpineCorner c, BarRow bar, Radius r) {"));
    }

    [Test]
    public void ACornerNeedsNoRow()
    {
        SpineIr ir = Ir("[Corners(3)] void Place(Corner c, in Radius r, Round) { c.place(float2(c.primitive, 0), 0, 0, 0); }");
        SpineCornerSystem place = ir.CornerSystems.Single();
        Assert.That((place.Corner.PrimitiveType, place.Corner.Primitive), Is.EqualTo(((string?)null, (string?)null)));
        Assert.That(place.BodyText, Is.EqualTo("_spineShape_Place(_e, c, r);"));
    }

    [Test]
    public void AGridIsAMeshletOfTheLibrarys()
    {
        SpineIr ir = Ir("[Grid(24, 16)] float3 Place(GridPoint p, Round) { return float3(p.uv, 0); }");
        Assert.That(ir.GeometrySystems.Single().Meshlet.Parts, Is.EqualTo("_xsp_engine_dmesh__gridTiles(uint2(uint(24), uint(16)))"));
        Assert.That(ir.Helpers.Single(h => h.Name == "_spineShape_Place").Text, Does.StartWith("float3 _spineShape_Place(Entity _e, SpineGridAt p) {"));
        Refuses("[Grid(24, 16)] float3 Place(GridPoint p, Round) { return float3(p.uv, 0); }", "add 'using engine.mesh;'");
    }

    [Test]
    public void GeometryOnlyDraws()
    {
        Refuses("[Meshlet(4, 2)] void Place(Meshlet m, ref Radius r) { }", "Place: geometry only draws: take 'in Radius', not 'ref'");
        Refuses("[Meshlet(4, 2)] void Place(Meshlet m, Round) { Theme.n++; }", "Place: geometry only draws: it can't write Theme.n");
        Refuses("[Meshlet(4, 2)] void Place(Meshlet m, Round) { cmd.Spawn(Round); }", "Place: geometry only draws: cmd.Spawn belongs in a system");
        Refuses("void Frame() { Place(); } [Meshlet(4, 2)] void Place(Meshlet m, Round) { }", "geometry Place is called by");
    }

    [Test]
    public void GeometrySaysWhatItMakes()
    {
        Refuses("void Place(Meshlet m, Round) { }", "Place: geometry takes '[Meshlet(corners, triangles)]' and a 'Meshlet m'");
        Refuses("[Corners(3)] void Place(Meshlet m, Round) { }", "Place: geometry takes");
        Refuses("[Meshlet(MaxCorners, 2)] void Place(Meshlet m, Round) { }", "as numbers");
        Refuses("[Meshlet(4, 2)] void Place(Meshlet m, Round, !Radius) { }", "it can't filter out Radius");
        Refuses("[Meshlet(4, 2)] void Place(Meshlet m) { }", "geometry draws entities");
        Refuses("[Corners(3)] void Place(Corner c, BarRow a, BarRow b, Round) { }", "take one struct at most");
        Refuses("[Grid(4, 4)] void Place(GridPoint p, Round) { }", "returns where its point is, a float3, not void");
        Refuses("[Opaque] [Meshlet(4, 2)] void Place(Meshlet m, Round) { }", "[Opaque] is not a geometry setting");
    }
}
