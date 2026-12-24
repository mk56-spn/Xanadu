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

    private const string Cards = """
        scene Menu {
            Part Window {
                Card Left { Lit; Place(turn: 7); Inner { makeWords(9); Part Extra { } } Part Beside { } }
                Card { }
            }
        }
        scene Card { Part Face { Place(turn: 1); makeWords(1); Part Inner { Place(turn: 2); makeWords(2); } } }
        """;

    [Test]
    public void ASceneInAnotherIsSpawnedThereWithItsChanges()
    {
        Assert.That(Problems(Cards), Is.Empty);
        SceneBlockItem[] read = [.. FrameParser.ParseFile("menu.xs", Cards).Items.OfType<SceneBlockItem>()];
        uint menu = read[0].Shape, card = read[1].Shape;
        string[] spawned = [.. SceneBlocks.Lowered("menu.xs", Cards).Split('\n')
            .SelectMany(l => l.Split(';')).Where(l => l.Contains("cmd.Spawn")).Select(l => l[l.IndexOf("cmd.")..])];
        Assert.That(spawned, Is.EqualTo(new[]
        {
            $"cmd.Spawn(Part, Window, _sceneNode_Menu(0, {menu}))",
            $"cmd.SpawnChild(_scene0, Part, Place(turn: 7), makeWords(1), Lit, Face, Left, _sceneNode_Menu(1, {menu}))",
            $"cmd.SpawnChild(_scene1, Part, Place(turn: 2), makeWords(9), Inner, _sceneNode_Menu(2, {menu}))",
            $"cmd.SpawnChild(_scene2, Part, Extra, _sceneNode_Menu(3, {menu}))",
            $"cmd.SpawnChild(_scene1, Part, Beside, _sceneNode_Menu(4, {menu}))",
            $"cmd.SpawnChild(_scene0, Part, Place(turn: 1), makeWords(1), Face, _sceneNode_Menu(5, {menu}))",
            $"cmd.SpawnChild(_scene5, Part, Place(turn: 2), makeWords(2), Inner, _sceneNode_Card(1, {card}))",
        }));
    }

    [Test]
    public void AUseThatCantBeIsToldOnItsLine()
    {
        const string twoTops = "scene Menu { Part {\n Pair { } } }\nscene Pair { Part { } Part { } }";
        const string round = "scene Menu { Part { Loop { } } }\nscene Loop { Part {\n Menu { } } }";
        Assert.That(() => SceneBlocks.Lowered("menu.xs", twoTops), Throws.InstanceOf<XsError>().With.Message.Contains("(2)").And.Message.Contains("2 entities at its top"));
        Assert.That(() => SceneBlocks.Lowered("menu.xs", round), Throws.InstanceOf<XsError>().With.Message.Contains("inside itself"));
    }

    /// <summary>What INSPECT and the UI tab do with a value of an entity a use changed: it is written in the use, not in the used scene.</summary>
    [Test]
    public void AValueOfAUseIsWrittenInTheUse()
    {
        uint menu = FrameParser.ParseFile("menu.xs", Cards).Items.OfType<SceneBlockItem>().First().Shape;
        Assert.That(SceneSource.Set(Cards, "Menu", 1, menu, "Place", Fields, 1, [8]).Text, Is.EqualTo(Cards.Replace("turn: 7", "turn: 8")));
        Assert.That(SceneSource.Set(Cards, "Menu", 2, menu, "Place", Fields, 1, [8]).Refused, Does.Contain("gets Place from Inner"), "it isn't written there, and Card's own isn't changed for all");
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
