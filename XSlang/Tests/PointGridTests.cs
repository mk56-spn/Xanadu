using NUnit.Framework;
using XSlang.Compiler;

namespace XSlang.Tests;

/// <summary><c>each point v of grid (a, b) of entity e</c> lowers to a point function and a meshlet system (SpineGrids).</summary>
[TestFixture]
public sealed class PointGridTests
{
    private const string Src = """
        component Wave { float height; }
        tag Cloth;

        system cloth
            each point v of grid (24, 16) of entity e (in Wave w) with Cloth
        {
            float lift = v.uv.x;
            v.place(float3(v.uv.x, v.uv.y, w.height * lift));
        }
        """;

    private static SpineIr Ir() => SpineCompiler.CompileFrontEnd([("cloth.xs", Src)]).Ir!;

    [Test]
    public void ItBecomesAMeshletSystemPlacedByTheTransform()
    {
        SpineGeometrySystem draw = Ir().GeometrySystems.Single(system => system.Name == "cloth");
        Assert.That(draw.Meshlet.Parts, Is.EqualTo("meshTilesOf(uint2(uint(24), uint(16)))"));
        Assert.That(draw.Meshlet.Columns!.Select(column => column.Type), Is.EqualTo(new[] { "Wave", "Transform" }));
        Assert.That(draw.Meshlet.With, Is.EqualTo(new[] { "Cloth" }));
    }

    [Test]
    public void ItsBodyIsAPointFunctionOnItsOwnLines()
    {
        SpineHelper point = Ir().Helpers.Single(helper => helper.Name == "_spineGrid_cloth");
        Assert.That(point.Line, Is.EqualTo(6));
        Assert.That(point.Text, Does.StartWith("groupshared float3 _spineGridAt_cloth[121]; float3 _spineGrid_cloth(float2 _uv, uint _eid, Wave w) { SpineGridPoint v = spineGridPoint(_uv, _eid);"));
        Assert.That(point.Text.Split('\n')[2].Trim(), Is.EqualTo("v.place(float3(v.uv.x, v.uv.y, w.height * lift));"));
        Assert.That(point.Text, Does.EndWith("return v.at; }"));
    }
}
