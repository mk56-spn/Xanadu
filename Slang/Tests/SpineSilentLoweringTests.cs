using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using XSlang;
using XSlang.Compiler;
using XSlang.Frames;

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
        CompileResult front = FrameCompiler.CompileFrontEnd([("t.xs", src)], [SpineCpuComponents.Source], false);
        Assert.That(front.Success, Is.True, string.Join("\n", front.Problems));
        return front.Ir!;
    }

    /// <summary>The program's Slang, its files all in one unit.</summary>
    private static SpineSlangCodegen.EmittedModule Emit(SpineIr ir) =>
        SpineSlangCodegen.EmitAll(ir, new SpineOwners(ir, SpineUnits.Of([])));

    [TestCase("void Frame() { Add(); }\nvoid Add() { Entity e = cmd.Spawn(); cmd.Add(e, Bogus); }", "Bogus")]
    [TestCase("void Frame() { Drop(); }\nvoid Drop() { Entity e = cmd.Spawn(); cmd.Remove(e, Bogus); }", "Bogus")]
    [TestCase("tag On;\nvoid Frame() { Add(); }\nvoid Add() { Entity e = cmd.Spawn(); cmd.Add(e, On(1)); }", "tag")]
    [TestCase("component Box { float x; }\nvoid Frame() { Move(); }\nvoid Move(in Ghost g) { }", "Ghost")]
    [TestCase("component Box { float x; }\nvoid Frame() { Move(); }\nvoid Move(in Box b, Missing) { }", "Missing")]
    [TestCase("component Box { float x; }\nvoid Frame() { Move(); }\nvoid Move(in Box b, !Missing) { }", "Missing")]
    [TestCase("component Box { float x; }\nvoid Frame() { }\ncolour BoxLook(in Ghost g, Pixel px) { return float4(1, 1, 1, 1); }", "Ghost")]
    [TestCase("component Box { float x; }\nvoid Frame() { }\ncolour BoxLook(ref Box b, Pixel px) { return float4(1, 1, 1, 1); }", "in")]
    public void UnknownAndUnwritableNamesAreRefused(string src, string names)
    {
        var error = Assert.Throws<XsError>(() => SpineBackend.CompileFrames([("cols.xs", src)]));
        Assert.That(error!.Message, Does.Contain(names));
    }

    [Test]
    public void AccessorsThroughAnEntityCheckItsRevision()
    {
        const string src = """
            component Node { float2 size; }
            tag Hot;
            void Frame() { Lay(); }
            void Lay(Entity e, in Node n)
            {
                if (has<Node>(e)) at<Node>(e)->size += n.size;
                Node copy = get<Node>(e);
                set<Node>(e, copy);
            }
            """;
        string header = Emit(Ir(src)).Text;

        Assert.That(header, Does.Contain("->rev == e.gen"));
        Assert.That(header, Does.Contain("bool _spineHas_Node(Entity e) { return _spineHasKind(e,"));
        Assert.That(header, Does.Contain("Node* _spineAt_Node(Entity e) { return (Node*)(_spinePoolAt() + _spineRowOf(e,"));
        Assert.That(header, Does.Contain("Node _spineGet_Node(Entity e) { return _spineOf_Node(_spineRowOf(e,"));
        Assert.That(header, Does.Contain("void _spineSet_Node(Entity e, Node v) { if (_spineSame(e))"));
        Assert.That(header, Does.Contain("bool _spineHas_Hot(Entity e) { return _spineHasKind(e,"));
        Assert.That(header, Does.Contain("Entity entityOf(uint id)"));
    }

    [Test]
    public void EntitiesTheCodegenMakesCarryTheirRevision()
    {
        const string src = """
            component Tint { float4 colour; }
            void Frame() { }
            colour TintLook(in Tint t, Pixel px) { return t.colour; }
            [Corners(6)] void TintCorner(Corner c, Entity e, in Tint t)
            {
                c.place(float2(0.0, 0.0), float2(0.0, 0.0), float2(1.0, 1.0));
            }
            """;
        SpineSlangCodegen.EmittedModule emitted = Emit(Ir(src));
        string fragment = emitted.FragmentEntries.Single().Suffix;
        string vertex = emitted.VertexEntries.Single(e => e.Name == "TintCorner").Suffix;
        Assert.That(fragment, Does.Contain("_spineNodes()[_in.entityId].rev"));
        Assert.That(vertex, Does.Contain("_spineNodes()[_base].rev"));
    }

    [Test]
    public void AnEarlyReturnWritesInoutColumnsBack()
    {
        const string src = """
            component Heat { float h; }
            void Frame() { Cool(); }
            void Cool(ref Heat heat)
            {
                if (heat.h < 0.0) return;
                heat.h = heat.h - 1.0;
            }
            """;
        string body = Emit(Ir(src)).ComputeEntries.Single(e => e.Name == "Cool__0").Suffix;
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
            void Frame() { Tick(); }
            void Tick(ref Buff b)
            {
                if (b.left <= 0.0) return;
                b.left -= 1.0;
            }
            """;
        string body = Emit(Ir(src)).ComputeEntries.Single(e => e.Name == "Tick__0").Suffix;
        int ret = body.LastIndexOf("return;", System.StringComparison.Ordinal);
        int write = body.IndexOf("_relRow->value = b;", System.StringComparison.Ordinal);
        Assert.That(ret, Is.GreaterThanOrEqualTo(0));
        Assert.That(write, Is.GreaterThanOrEqualTo(0));
        Assert.That(write, Is.LessThan(ret), "the relation row is written back before an early return");
    }
}
