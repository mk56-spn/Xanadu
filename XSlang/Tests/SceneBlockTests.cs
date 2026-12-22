using System.Linq;
using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>A <c>scene</c> block: entities as a tree of values, the system that spawns them, and a value written back into its source.</summary>
public sealed class SceneBlockTests
{
    private const string Kinds = """
        component Place { float2 at; float turn; }
        component Words { uint count; }
        tag Lit;
        prefab Part { Place; }
        Words makeWords(uint n) { Words w; w.count = n; return w; }
        singleton Game { float margin; }
        void Frame() { Move(); }
        void Move(ref Place p) { p.turn += 1; }
        """;

    private const string Scene = """
        scene Menu
        {
            // The window, and what is in it.
            Part Window {
                Place(at: float2(640, -8.5), turn: 5); Lit;
                Part Quit { Place(float2( 1, 2 )); makeWords(4); }
                Part { Place(float2(Game.margin * 2, 40)); }
            }
            Part { }
        }
        """;

    private static readonly string[] Fields = ["at", "turn"];

    private static string[] Problems(string scene) =>
        [.. FrameProgram.Of([("menu.xs", SceneBlocks.Lowered("menu.xs", $"{scene}\nvoid Start() {{ Menu(); }}\n{Kinds}"))]).Problems.Select(p => $"{p.Line}: {p.Problem}")];

    private static SceneWrite Set(int entity, string component, int field, params double[] value) =>
        SceneSource.Set(Scene, "Menu", entity, Read(Scene).Shape, component, Fields, field, value);

    private static SceneBlockItem Read(string scene) => FrameParser.ParseFile("menu.xs", scene).Items.OfType<SceneBlockItem>().Single();

    [Test]
    public void ASceneIsATreeOfEntitiesNumberedAsWritten()
    {
        SceneBlockItem scene = Read(Scene);
        Assert.That(scene.Nodes.Select(n => (n.Prefab, n.Name, n.Members.Count)),
            Is.EqualTo(new[] { ("Part", "Window", 2), ("Part", "Quit", 2), ("Part", null, 1), ("Part", null, 0) }));
        Assert.That(scene.Roots.Select(r => r.Children.Count), Is.EqualTo(new[] { 2, 0 }));
    }

    [Test]
    public void ItLowersToASystemThatSpawnsIt()
    {
        Assert.That(Problems(Scene), Is.Empty);
        string lowered = SceneBlocks.Lowered("menu.xs", Scene);
        Assert.That(lowered, Does.Contain("tag Window; tag Quit;"));
        Assert.That(lowered, Does.Contain("cmd.SpawnChild(_scene0, Part, Place(float2( 1, 2 )), makeWords(4), Quit, _sceneNode_Menu(1, "));
        Assert.That(lowered.Split('\n'), Has.Length.EqualTo(Scene.Split('\n').Length), "every line keeps its number");
    }

    [Test]
    public void ErrorsPointAtTheScene()
    {
        Assert.That(Problems(Scene.Replace("Part { }", "Part { Nothing(3); }")), Has.Some.StartsWith("9: "));
        Assert.That(Problems(Scene.Replace("Part { }", "Part { for (;;) { } }")), Has.Some.Contains("'for' belongs in a system"));
        Assert.That(Problems(Scene.Replace("Part { }", "Part Quit { }")), Has.Some.Contains("Quit is named twice"));
        Assert.That(Problems(Scene.Replace("Part { }", "Part { Part { } Lit; }")), Has.Some.Contains("write Lit before the entities inside Part"));
    }

    [Test]
    public void AWriteReplacesOnlyTheNumbersThatChanged()
    {
        Assert.That(Set(0, "Place", 0, 640, 12).Text, Is.EqualTo(Scene.Replace("-8.5", "12")));
        Assert.That(Set(0, "Place", 1, -0.25).Text, Is.EqualTo(Scene.Replace("turn: 5", "turn: -0.25")));
        Assert.That(Set(1, "Place", 0, 1, 7).Text, Is.EqualTo(Scene.Replace("( 1, 2 )", "( 1, 7 )")));
        Assert.That(Set(0, "Place", 0, 640, -8.5).Text, Is.EqualTo(Scene), "the same value changes nothing");
    }

    [Test]
    public void AFieldLeftOutIsAdded() =>
        Assert.That(Set(1, "Place", 1, 30).Text, Is.EqualTo(Scene.Replace("( 1, 2 ))", "( 1, 2 ), turn: 30)")));

    [Test]
    public void AValueCodeWorksOutIsLeftAlone()
    {
        SceneWrite write = Set(2, "Place", 0, 9, 40);
        Assert.That((write.Text, write.Line), Is.EqualTo(((string?)null, 7)));
        Assert.That(write.Refused, Does.Contain("worked out by code: float2(Game.margin * 2, 40)"));
        Assert.That(Set(3, "Place", 0, 9, 40).Refused, Does.Contain("gets Place from Part"));
    }

    [Test]
    public void AnEntityOfAnotherShapeIsNotWritten()
    {
        uint shape = Read(Scene).Shape;
        Assert.That(Read(Scene.Replace("640", "7")).Shape, Is.EqualTo(shape), "values don't change it");
        string more = Scene.Replace("Part Quit {", "Part { } Part Quit {");
        Assert.That(SceneSource.Set(more, "Menu", 1, shape, "Place", Fields, 0, [3, 4]).Refused, Does.Contain("RESET spawns them"));
        Assert.That(Read(Scene.Replace("Part Quit {", "Part Exit {")).Shape, Is.Not.EqualTo(shape));
        Assert.That(Read("scene A { P { P { } } P { } }").Shape, Is.Not.EqualTo(Read("scene A { P { } P { P { } } }").Shape));
    }
}
