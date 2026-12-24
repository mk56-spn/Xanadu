using System.Linq;
using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>Entities put into a scene's source, moved about in it, copied, named and taken out (<see cref="SceneEdit"/>).</summary>
public sealed class SceneEditTests
{
    private const string Scene = """
        // before
        scene Menu {
            ui.Column Board {
                ui.Box(float2(1, 2), 3);

                // The way out.
                ui.Button Quit {
                    ui.buttonText("Quit");
                }
                ui.Row { }
            }
        }
        // after
        """;

    /// <summary>The scene's tree: each entity's prefab and name, what is in it in brackets.</summary>
    private static string Tree(string? text)
    {
        return string.Join(" ", FrameParser.ParseFile("menu.xs", text!).Items.OfType<SceneBlockItem>().Single().Roots.Select(Of));
        static string Of(SceneNode n) => $"{n.Prefab[3..]}{(n.Name is null ? "" : ":" + n.Name)}{(n.Children.Count == 0 ? "" : $"[{string.Join(" ", n.Children.Select(Of))}]")}";
    }

    [TestCase(0, -1, "Column:Board[Button:Quit Row Label]", 3)]
    [TestCase(0, 1, "Column:Board[Label Button:Quit Row]", 1)]
    [TestCase(2, -1, "Column:Board[Button:Quit Row[Label]]", 3)]
    [TestCase(-1, -1, "Column:Board[Button:Quit Row] Label", 3)]
    [TestCase(-1, 0, "Label Column:Board[Button:Quit Row]", 0)]
    public void AnEntityGoesInWhereAsked(int parent, int before, string tree, int number)
    {
        SceneEdited edit = SceneEdit.Insert(Scene, "Menu", parent, before, "ui.Label {\n    ui.buttonText(\"Hi\");\n}");
        Assert.That(Tree(edit.Text), Is.EqualTo(tree));
        Assert.That(edit.Number, Is.EqualTo(number));
        Assert.That(edit.Text, Does.StartWith("// before\n").And.EndsWith("// after").And.Contain("// The way out.\n        ui.Button Quit {"));
    }

    [Test]
    public void ContainersNestAsDeepAsAsked()
    {
        string text = "scene S { }";
        int at = -1;
        for (int i = 0; i < 4; i++)
        {
            SceneEdited edit = SceneEdit.Insert(text, "S", at, -1, "ui.Column {\n    ui.Box(float2(1, 2), 3);\n}");
            (text, at) = (edit.Text!, edit.Number);
        }

        Assert.That(Tree(text), Is.EqualTo("Column[Column[Column[Column]]]"));
        Assert.That(at, Is.EqualTo(3));
        Assert.That(text, Does.Contain("\n                ui.Column {\n                    ui.Box(float2(1, 2), 3);\n                }\n            }"));
    }

    [Test]
    public void AnEntityMovesWithWhatIsInItAndItsComment()
    {
        SceneEdited into = SceneEdit.Move(Scene, "Menu", 1, 2, -1);
        Assert.That(Tree(into.Text), Is.EqualTo("Column:Board[Row[Button:Quit]]"));
        Assert.That(into.Number, Is.EqualTo(2));
        Assert.That(into.Text, Does.Contain("            // The way out.\n            ui.Button Quit {\n                ui.buttonText(\"Quit\");\n            }"));
        SceneEdited back = SceneEdit.Move(into.Text!, "Menu", 2, 0, 1);
        Assert.That(Tree(back.Text), Is.EqualTo("Column:Board[Button:Quit Row]"));
        Assert.That(Tree(SceneEdit.Move(Scene, "Menu", 1, -1, -1).Text), Is.EqualTo("Column:Board[Row] Button:Quit"));
        Assert.That(SceneEdit.Move(Scene, "Menu", 0, 2, -1).Refused, Does.Contain("inside itself"));
    }

    [Test]
    public void ACopyHasNamesOfItsOwn()
    {
        SceneEdited edit = SceneEdit.Duplicate(Scene, "Menu", 0);
        Assert.That(Tree(edit.Text), Is.EqualTo("Column:Board[Button:Quit Row] Column:Board2[Button:Quit2 Row]"));
        Assert.That(edit.Number, Is.EqualTo(3));
        Assert.That(Tree(SceneEdit.Duplicate(Scene, "Menu", 1).Text), Is.EqualTo("Column:Board[Button:Quit Button:Quit2 Row]"));
    }

    [Test]
    public void AnEntityIsTakenOutAndNamed()
    {
        Assert.That(Tree(SceneEdit.Remove(Scene, "Menu", 1).Text), Is.EqualTo("Column:Board[Row]"));
        Assert.That(SceneEdit.Remove(Scene, "Menu", 1).Text, Does.Not.Contain("way out"));
        Assert.That(SceneEdit.Remove(Scene, "Menu", 1).Number, Is.EqualTo(0));
        Assert.That(Tree(SceneEdit.Rename(Scene, "Menu", 2, "Bar").Text), Is.EqualTo("Column:Board[Button:Quit Row:Bar]"));
        Assert.That(Tree(SceneEdit.Rename(Scene, "Menu", 1, "").Text), Is.EqualTo("Column:Board[Button Row]"));
        Assert.That(SceneEdit.Rename(Scene, "Menu", 2, "Quit").Refused, Is.Not.Null);
    }

    [Test]
    public void AComponentIsPutInReplacedAndDropped()
    {
        string placed = SceneEdit.Put(Scene, "Menu", 1, "ui.Position(float2(5, 6))").Text!;
        Assert.That(placed, Does.Contain("ui.buttonText(\"Quit\");\n            ui.Position(float2(5, 6));\n        }"));
        Assert.That(SceneEdit.Put(placed, "Menu", 1, "ui.Position(float2(7, 8))").Text, Does.Contain("float2(7, 8)").And.Not.Contain("float2(5, 6)"));
        Assert.That(SceneEdit.Drop(placed, "Menu", 1, "ui.Position").Text, Is.EqualTo(Scene));
        Assert.That(SceneEdit.Put(Scene, "Menu", 2, "ui.Position(float2(5, 6))").Text, Does.Contain("ui.Row { ui.Position(float2(5, 6)); }"));
    }

    [TestCase("using ui.ui2d as ui;", "ui.")]
    [TestCase("using ui.ui2d;", "")]
    [TestCase("using ui.theme;", null)]
    public void TheModulesNameInAFileIsFound(string text, string? prefix) => Assert.That(SceneEdit.Prefix(text, "ui.ui2d"), Is.EqualTo(prefix));
}
