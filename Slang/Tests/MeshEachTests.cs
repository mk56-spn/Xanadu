using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Mesh draws written for what they draw lower to plain <c>[MeshDraw]</c>s: a shape's type gives the sizes, <c>each:</c>
/// gives the copies and what each is handed, <c>count:</c> becomes the task stage.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MeshEachTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    [Test]
    public void AShapeGivesTheDrawItsSizes()
    {
        string lowered = BuildMeshEach.Lower("""
            [MeshDraw(shade: look)]
            mesh.Star<6> star() { return mesh.Star<6>(40); }
            """);

        Assert.That(lowered, Does.Contain("[MeshDraw(13, 12, shade: look)]\nMeshPart star(MeshPart m)"));
        Assert.That(lowered, Does.Contain("return m.shaped(starEach());"));
        Assert.That(lowered, Does.Contain("mesh.Star<6> starEach()"));
    }

    [Test]
    public void AGridIsACopyForEveryCellAndCountIsTheTask()
    {
        string lowered = BuildMeshEach.Lower("""
            static const uint ACROSS = 8;
            uint starsIn(Cell c) { return c.index % 3; }
            [MeshDraw(each: grid(ACROSS, 6), count: starsIn, shade: look)] [OneSided]
            mesh.Polygon<ACROSS> star(Cell c, uint nth) { return mesh.Polygon<ACROSS>(10); }
            """);

        Assert.That(lowered, Does.Contain("[MeshDraw(9, 8, shade: look, task: star_count, copies: ACROSS * 6)] [OneSided]"));
        Assert.That(lowered, Does.Contain("return starsIn(Cell(copy, uint2(ACROSS, 6), boxSize));"));
        Assert.That(lowered, Does.Contain("return m.shaped(starEach(Cell(copy, uint2(ACROSS, 6), boxSize), launch));"));
    }

    [Test]
    public void ALivesDropsItsDeadBeforeTheMeshStage()
    {
        string lowered = BuildMeshEach.Lower("""
            struct Spark { float2 at; };
            [Size(64)] Lives<Spark> sparks;
            [MeshDraw(each: sparks, shade: look)]
            mesh.Quad speck(Spark s, Life life) { return mesh.Quad(float2(4)).moved(s.at); }
            """);

        Assert.That(lowered, Does.Contain("if (!sparks_lives[copy].alive) return 0;"));
        Assert.That(lowered, Does.Contain("[MeshDraw(4, 2, shade: look, task: speck_count, copies: 64)]"));
        Assert.That(lowered, Does.Contain("speckEach(sparks_items[copy], sparks_lives[copy])"));
    }

    [Test]
    public void APartPlacingItsOwnCornersKeepsItsSizes()
    {
        string lowered = BuildMeshEach.Lower("""
            [MeshDraw(3, 1, each: grid(2, 2), shade: look)]
            MeshPart tri(Cell c, MeshPart m) { return m; }
            """);

        Assert.That(lowered, Does.Contain("[MeshDraw(3, 1, shade: look, copies: 2 * 2)]"));
        Assert.That(lowered, Does.Contain("return triEach(Cell(copy, uint2(2, 2), boxSize), m);"));
    }

    [Test]
    public void APlainMeshDrawIsLeftAlone()
    {
        const string source = "[MeshDraw(3, 1, shade: look)]\nMeshPart tri(MeshPart m) { return m; }\n";

        Assert.That(BuildMeshEach.Lower(source), Is.EqualTo(source));
    }

    [Test]
    public void NthNeedsACount()
    {
        var problem = Assert.Throws<BuildProblem>(() => BuildMeshEach.Lower("""
            [MeshDraw(each: grid(2, 2), shade: look)]
            mesh.Quad q(Cell c, uint nth) { return mesh.Quad(float2(4)); }
            """))!;

        Assert.That(problem.Message, Does.Contain("count:"));
    }

    [Test]
    public void AShapeSaysItsOwnSizes()
    {
        var problem = Assert.Throws<BuildProblem>(() => BuildMeshEach.Lower("""
            [MeshDraw(13, 12, shade: look)]
            mesh.Star<6> star() { return mesh.Star<6>(40); }
            """))!;

        Assert.That(problem.Message, Does.Contain("no sizes"));
    }
}
