using System.Linq;
using NUnit.Framework;
using XSlang.Compiler;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>Prefabs are numbered in tree order and take no tag (<see cref="SpineIr.Prefabs"/>).</summary>
[TestFixture]
public sealed class FramePrefabNumberTests
{
    private static SpineIr Lower(params (string File, string Text)[] files)
    {
        CompileResult result = FrameCompiler.CompileFrontEnd(files, []);
        Assert.That(result.Ir, Is.Not.Null);
        return result.Ir!;
    }

    [Test]
    public void APrefabAndWhatIsBuiltOnItAreNumbersInARow()
    {
        SpineIr ir = Lower(("a.xs", """
            component Size { uint n; }
            tag Shown;
            prefab Leaf : Card { Shown; }
            prefab Other { Size(1u); }
            prefab Card { Size(2u); }
            prefab Big : Leaf { }
            prefab Late : Card { }
            singleton Panel : Card { Shown; }
            void Frame() { }
            """));
        Assert.That(ir.Tags.Select(t => t.Name), Is.EqualTo(new[] { "FillsTarget", "Shown" }), "no prefab is a tag");
        Assert.That(ir.Prefabs.Select(p => (p.Name, p.Number, p.Span)), Is.EqualTo(new[]
        {
            ("Other", 1, 1), ("Card", 2, 5), ("Leaf", 3, 2), ("Big", 4, 1), ("Late", 5, 1), ("Panel", 6, 1),
        }));
        Assert.That(ir.WithBases("Big"), Is.EquivalentTo(new[] { "Big", "Leaf", "Card" }));
        Assert.That(ir.WithBases("Size"), Is.EqualTo(new[] { "Size" }));
    }

    [Test]
    public void PrefabsOfOneNameInTwoModulesKeepTheirOwnTrees()
    {
        SpineIr ir = Lower(
            ("a.xs", "using b;\nprefab Card { }\nprefab Mine : Card { }\nvoid Frame() { Make(); }\nvoid Make() { cmd.Spawn(Mine); }"),
            ("b.xs", "prefab Card { }\nprefab Theirs : Card { }\nprefab More : Card { }\nvoid Start() { Make(); }\nvoid Make() { cmd.Spawn(Theirs); }"));
        SpinePrefab[] cards = [.. ir.Prefabs.Where(p => p.Name.EndsWith("Card"))];
        Assert.That(cards.Select(c => c.Name).Distinct().Count(), Is.EqualTo(2));
        Assert.That(cards.Select(c => c.Span), Is.EquivalentTo(new[] { 2, 3 }));
        Assert.That(ir.Prefabs.Select(p => p.Number), Is.EqualTo(new[] { 1, 2, 3, 4, 5 }));
    }
}
