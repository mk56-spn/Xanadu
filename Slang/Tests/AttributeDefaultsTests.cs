using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>What a pass or draw takes when its sizes are left out, and <c>counts:</c> naming a mesh pool.</summary>
public sealed class AttributeDefaultsTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static BuildPass Pass(string code, string name) =>
        StackBuild.Of("import xanadu;\n" + code)!.Passes.Single(pass => pass.Name == name);

    [Test]
    public void APassLeftWithoutThreadsRuns64AGroup() =>
        Assert.That(Pass("[Size(8)] List<uint> n;\n[Pass(over: 8)] void fill(uint i) { n[i] = i; }\nvoid graph() { fill(); }\n", "fill").Threads, Is.EqualTo(64));

    [Test]
    public void APixelPassLeftBareTiles8By8()
    {
        BuildPass pass = Pass("Image<float4> shown;\n[Pixels] void paint(ItemInput i, Canvas canvas) { shown[group.pixel] = 1; }\nvoid graph() { paint(); present(shown); }\n", "paint");
        Assert.That(pass.Pixels, Is.EqualTo((8, 8)));
        Assert.That(pass.PixelsOver, Is.Null);
    }

    [Test]
    public void APixelPassOverAnImageNeedNotSayItsTile()
    {
        BuildPass pass = Pass("[Scale(0.5)] Image<float4> glow;\n[Pixels(over: glow)] void paint(ItemInput i, Canvas canvas) { glow[group.pixel] = 1; }\nvoid graph() { paint(); present(glow); }\n", "paint");
        Assert.That(pass.Pixels, Is.EqualTo((8, 8)));
        Assert.That(pass.PixelsOver, Is.EqualTo("glow"));
    }

    [Test]
    public void ADrawLeftWithoutAGridIsOneCell() =>
        Assert.That(Pass("Image<float4> shown;\nfloat4 look(ItemInput i) { return 1; }\n[Draw(shade: look)] ItemVertex dot(ItemVertex v) { return v; }\nvoid graph() { dot(shown); present(shown); }\n", "dot").Draw!.Value.Item1, Is.EqualTo(1));

    [Test]
    public void AMeshDrawLeftWithoutSizesMakesAPoolPage()
    {
        BuildPass pass = Pass("Image<float4> shown;\nfloat4 look(ItemInput i) { return 1; }\n[MeshDraw(shade: look)] MeshPart part(MeshPart m) { return m; }\nvoid graph() { part(shown); present(shown); }\n", "part");
        Assert.That(pass.Mesh, Is.EqualTo((128, 128, (string?)null, (string?)null)));
    }

    [Test]
    public void CountsNamingAMeshPoolReadItsPage()
    {
        BuildPass pass = Pass("[Size(4)] Meshes pool;\nImage<float4> shown;\nfloat4 look(ItemInput i) { return 1; }\n[MeshDraw(shade: look, counts: pool, copies: 4)] MeshPart part(MeshPart m) { return m; }\nvoid graph() { part(shown); present(shown); }\n", "part");
        Assert.That(pass.Mesh!.Value.Counts, Is.EqualTo("pool.counts"));
    }
}
