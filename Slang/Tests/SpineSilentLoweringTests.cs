using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Lowering correctness found by the 2026-12-17 survey: entity handles check their revision, every return writes inout
/// columns back, and statements the compiler cannot lower are refused rather than dropped.
/// </summary>
[TestFixture]
public sealed class SpineSilentLoweringTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private static SpineIr Ir(string src)
    {
        CompileResult front = SpineCompiler.CompileFrontEnd([("t.xs", src)]);
        Assert.That(front.Success, Is.True, string.Join("\n", front.Problems));
        return front.Ir!;
    }

    /// <summary>The program's Slang, its files all in one unit.</summary>
    private static SpineSlangCodegen.EmittedModule Emit(SpineIr ir) =>
        SpineSlangCodegen.EmitAll(ir, new SpineOwners(ir, SpineUnits.Of([])));

    private static XsError LoweringError(string src)
    {
        SpineIr ir = Ir(src);
        return Assert.Throws<XsError>(() => Emit(ir))!;
    }

    [TestCase("system s once { let e = spawn; add Bogus to e; }", "Bogus")]
    [TestCase("system s once { let e = spawn; remove Bogus from e; }", "Bogus")]
    [TestCase("tag On; system s once { let e = spawn; add On(1) to e; }", "tag")]
    public void UnknownAddAndRemoveAreRefused(string src, string names)
    {
        XsError error = LoweringError(src);
        Assert.That(error.Message, Does.Contain(names));
        Assert.That(error.Line, Is.EqualTo(1));
    }

    [Test]
    public void AccessorsThroughAnEntityCheckItsRevision()
    {
        const string src = """
            component Node { float2 size; }
            tag Hot;
            system lay each entity e (in Node n)
            {
                if (has<Node>(e)) at<Node>(e)->size += n.size;
                Node copy = get<Node>(e);
                set<Node>(e, copy);
            }
            """;
        string header = Emit(Ir(src)).Text;

        Assert.That(header, Does.Contain("_spineLive(Entity e)"));
        Assert.That(header, Does.Contain("n.rev == e.gen"));
        Assert.That(header, Does.Contain("bool _spineHas_Node(Entity e) { return _spineLive(e)"));
        Assert.That(header, Does.Contain("Node* _spineAt_Node(Entity e) { return _spineHas_Node(e)"));
        Assert.That(header, Does.Contain("Node _spineGet_Node(Entity e) { return _spineHas_Node(e)"));
        Assert.That(header, Does.Contain("void _spineSet_Node(Entity e, Node v) { if (_spineSame(e))"));
        Assert.That(header, Does.Contain("bool _spineHas_Hot(Entity e) { return _spineLive(e)"));
        Assert.That(header, Does.Contain("Entity entityOf(uint id)"));
    }

    [Test]
    public void EntitiesTheCodegenMakesCarryTheirRevision()
    {
        const string src = """
            component Tint { float4 colour; }
            system look each fragment px of entity e (in Tint t)
            {
                merge t.colour into e.target;
            }
            system corner each corner c < 6 of P p of entity e (in Tint t)
            {
                c.place(float2(0.0, 0.0), float2(0.0, 0.0), float2(1.0, 1.0));
            }
            """;
        SpineSlangCodegen.EmittedModule emitted = Emit(Ir(src));
        string fragment = emitted.FragmentEntries.Single().Suffix;
        string vertex = emitted.VertexEntries.Single(e => e.Name == "corner").Suffix;
        Assert.That(fragment, Does.Contain("_spineNodes()[_in.entityId].rev"));
        Assert.That(vertex, Does.Contain("_spineNodes()[_base].rev"));
    }

    [Test]
    public void AnEarlyReturnWritesInoutColumnsBack()
    {
        const string src = """
            component Heat { float h; }
            system cool each entity e (inout Heat heat)
            {
                if (heat.h < 0.0) return;
                heat.h = heat.h - 1.0;
            }
            """;
        string body = Emit(Ir(src)).ComputeEntries.Single(e => e.Name == "cool").Suffix;
        int ret = body.LastIndexOf("return;", System.StringComparison.Ordinal);
        int write = body.IndexOf("= heat;", System.StringComparison.Ordinal);
        Assert.That(ret, Is.GreaterThanOrEqualTo(0));
        Assert.That(write, Is.GreaterThanOrEqualTo(0));
        Assert.That(write, Is.LessThan(ret), "the inout column is written back before an early return");
    }

    [Test]
    public void AnEarlyReturnWritesARelationRowBack()
    {
        const string src = """
            relation Buff by kind { uint kind; float left; }
            system tick each relation b of Buff
            {
                if (b.left <= 0.0) return;
                b.left -= 1.0;
            }
            """;
        string body = Emit(Ir(src)).ComputeEntries.Single(e => e.Name == "tick").Suffix;
        int ret = body.LastIndexOf("return;", System.StringComparison.Ordinal);
        int write = body.IndexOf("_relRow->value = b;", System.StringComparison.Ordinal);
        Assert.That(ret, Is.GreaterThanOrEqualTo(0));
        Assert.That(write, Is.GreaterThanOrEqualTo(0));
        Assert.That(write, Is.LessThan(ret), "the relation row is written back before an early return");
    }

    [TestCase("component Box { float x; }\nsystem move each entity e (in Ghost g) { }", "Ghost")]
    [TestCase("component Box { float x; }\nsystem look each entity e (in Box b) with Missing { }", "Missing")]
    [TestCase("component Box { float x; }\nsystem look each entity e (in Box b) without Missing { }", "Missing")]
    [TestCase("component Box { float x; }\nsystem move after ghost each entity e (in Box b) { }", "ghost")]
    [TestCase("component Box { float x; }\nsystem look each fragment px of entity e (in Ghost g) { merge float4(1.0) into e.target; }", "Ghost")]
    [TestCase("component Box { float x; }\nsystem look each fragment px of entity e (inout Box b) { merge float4(1.0) into e.target; }", "in")]
    [TestCase("component Box { float x; }\nsystem m each meshlet m (3 corners, 1 triangle) of entity e (in Box b) with Box { raster m; }", "tag")]
    public void UnknownAndUnreadableColumnsAndFiltersAreRefused(string src, string names)
    {
        var error = Assert.Throws<XsError>(() => SpineBackend.Compile([("cols.xs", src)]));
        Assert.That(error!.Message, Does.Contain(names));
    }
}
