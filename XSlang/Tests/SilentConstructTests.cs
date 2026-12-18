using NUnit.Framework;
using XSlang.Compiler;

namespace XSlang.Tests;

/// <summary>Constructs the parser accepts that the Spine lowering must refuse loudly (not drop without a word).</summary>
[TestFixture]
public sealed class SilentConstructTests
{
    private static XsError Refused(string src)
    {
        try
        {
            CompileResult result = SpineCompiler.CompileFrontEnd([("t.xs", src)]);
            Assert.That(result.Success, Is.False, "it compiled");
            return result.Problems[0];
        }
        catch (XsError error)
        {
            return error;
        }
    }

    [TestCase("list uint xs[4];", "list")]
    [TestCase("image float4 shown;", "image")]
    [TestCase("resource uint hits;", "resource")]
    [TestCase("query living = entity with Box max 4;", "query")]
    [TestCase("[Cached] block Gathered<Entity> living[4];", "block")]
    [TestCase("texture icon;", "texture")]
    [TestCase("present(shown);", "present")]
    public void StackDeclarationsAreRefusedByTheSpine(string declaration, string names)
    {
        XsError error = Refused(declaration + "\n");
        Assert.That(error.Message, Does.Contain(names));
        Assert.That(error.Line, Is.EqualTo(1));
    }

    [TestCase("pool Surface s[1] { format: rgba16f, bogus: 1 };", "bogus")]
    [TestCase("pool Surface s[1] { format: rgb999 };", "format")]
    [TestCase("pool Surface s[1] { life: forever };", "life")]
    [TestCase("pool Surface s[1] { mips: many };", "mips")]
    [TestCase("pool Surface s[1] { size: big };", "size")]
    [TestCase("pool Surface s[1] { depthStencil: yes };", "depthStencil")]
    [TestCase("pool Surface s[abc] { format: rgba16f };", "count")]
    [TestCase("pool Surface s[0] { format: rgba16f };", "at least 1")]
    [TestCase("pool Buffer b[abc] { type: float, rows: 4 };", "count")]
    public void PoolOptionsAreChecked(string declaration, string names)
    {
        XsError error = Refused(declaration + "\n");
        Assert.That(error.Message, Does.Contain(names));
        Assert.That(error.Line, Is.EqualTo(1));
    }

    private const string Tint = """
        component Tint { float4 colour; }
        system look each fragment px of entity e (in Tint t)
        {
            merge t.colour into e.target with blend mix;
        }
        """;

    [Test]
    public void AMergeNamesAKnownBlendAndATarget()
    {
        XsError blend = Refused(Tint.Replace("blend mix", "blend blendy"));
        Assert.That(blend.Message, Does.Contain("blendy"));
        Assert.That(blend.Line, Is.EqualTo(4));

        XsError target = Refused(Tint.Replace("into e.target", "into frame"));
        Assert.That(target.Message, Does.Contain("e.target"));
        Assert.That(target.Line, Is.EqualTo(4));

        XsError into = Refused("""
            component Tint { float4 colour; }
            system look each fragment px of entity e (in Tint t)
            {
                merge t.colour;
            }
            """);
        Assert.That(into.Message, Does.Contain("into"));
        Assert.That(into.Line, Is.EqualTo(4));
    }

    [Test]
    public void StencilTakesAKnownValueOnlyOnAFragment()
    {
        XsError unknown = Refused(Tint.Replace("system look", "[Stencil(Bogus)]\nsystem look"));
        Assert.That(unknown.Message, Does.Contain("Bogus"));
        Assert.That(unknown.Line, Is.EqualTo(2));

        XsError bare = Refused(Tint.Replace("system look", "[Stencil]\nsystem look"));
        Assert.That(bare.Message, Does.Contain("Stencil"));
        Assert.That(bare.Line, Is.EqualTo(2));

        XsError wrong = Refused("component Box { float x; }\n[Stencil(Volume)]\nsystem move each entity e (in Box b) { b.x += 1.0; }");
        Assert.That(wrong.Message, Does.Contain("fragment"));
        Assert.That(wrong.Line, Is.EqualTo(2));
    }

    [Test]
    public void FragmentOnlyAttributesAndReadsAreRefusedElsewhere()
    {
        XsError opaque = Refused("[Opaque]\nsystem move each i < 4 { }");
        Assert.That(opaque.Message, Does.Contain("fragment"));
        XsError order = Refused("[OrderDepth]\nsystem move each i < 4 { }");
        Assert.That(order.Message, Does.Contain("fragment"));
        XsError backdrop = Refused("component Box { float x; }\nsystem move each entity e (in Box b) reads backdrop { b.x += 1.0; }");
        Assert.That(backdrop.Message, Does.Contain("fragment"));
    }

    [TestCase("system move of Sim each i < 4 { }", "of Sim")]
    [TestCase("system s launched by next once { }\nblock Commands next[4];", "Commands")]
    [TestCase("[Fitted(float2(10, 10))] system s once { }", "Fitted")]
    [TestCase("system d each k given by host { raster 4 corners of f as strip; }", "stack language")]
    [TestCase("system d each i < 4 { raster 4 corners of f as strip; }", "stack language")]
    [TestCase("system d each i < 4 { each fragment ItemInput f { merge 1 into frame; } }", "each fragment")]
    [TestCase("inbox float4 rows;\nsystem s each i < 4 in rows { }", "in/out")]
    public void StackOnlySystemFormsAreRefused(string src, string names)
    {
        XsError error = Refused(src);
        Assert.That(error.Message, Does.Contain(names));
    }

    [Test]
    public void MeshletStackOptionsAreRefused()
    {
        XsError launch = Refused("system s launch grid(2, 2) each meshlet m (3 corners, 1 triangle) { raster m; }");
        Assert.That(launch.Message, Does.Contain("launch"));
        XsError counts = Refused("system s each meshlet m (3 corners, 1 triangle) counts c { raster m; }");
        Assert.That(counts.Message, Does.Contain("counts"));
        XsError shape = Refused("system s each meshlet m (SphereSurface) { raster m; }");
        Assert.That(shape.Message, Does.Contain("Shape"));
    }

    [Test]
    public void StructuralStatementsOutsideDoll1AreRefused()
    {
        XsError error = Refused("""
            component Tint { float4 colour; }
            system look each fragment px of entity e (in Tint t)
            {
                spawn;
                merge t.colour into e.target;
            }
            """);
        Assert.That(error.Message, Does.Contain("Doll 1"));
        Assert.That(error.Line, Is.EqualTo(4));
    }

    [Test]
    public void APointGridBodyHasNoBareReturn()
    {
        XsError error = Refused("""
            component Wave { float height; }
            system cloth each point v of grid (4, 4) of entity e (in Wave w)
            {
                if (w.height > 1.0) return;
                v.place(float3(0.0));
            }
            """);
        Assert.That(error.Message, Does.Contain("return"));
        Assert.That(error.Line, Is.EqualTo(4));
    }

    [Test]
    public void RowSystemsAndFromQueryAreStackForms()
    {
        XsError row = Refused("system s each row k (in float h) in xs { }\nlist float xs[4];");
        Assert.That(row.Message, Does.Contain("each row"));
        Assert.That(row.Line, Is.EqualTo(1));

        XsError query = Refused("component Box { float x; }\nsystem s each entity e (in Box b) from living { }\nquery living = entity with Box max 4;");
        Assert.That(query.Message, Does.Contain("from"));
        Assert.That(query.Line, Is.EqualTo(2));
    }
}
