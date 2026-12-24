using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>Scenes edited live: what a step does to the document at once, and that its source, written later, says the same.</summary>
[TestFixture]
public sealed class SceneDocumentTests
{
    private const uint None = SceneChange.None;
    private const string Text = """
        using ui.ui2d as ui;

        scene Menu
        {
            ui.Column Board
            {
                ui.Box(minSize: float2(200, 100), padding: 8);
                // The way out.
                ui.Button Quit { ui.buttonText("Quit"); }
                ui.Row { }
            }
        }
        """;

    private uint _group;

    private static SceneDocument Of(string text = Text) => new([("menu.xs", text)]);

    private SceneStep Do(SceneDocument document, params SceneChange[] changes)
    {
        SceneStep? step = document.Do(++_group, "menu.xs", "Menu", changes, out string? refused);
        Assert.That(refused, Is.Null);
        return step!;
    }

    private static string Lowered(SceneDocument document)
    {
        SceneLowered lowered = document.Lowering("menu.xs")();
        Assert.That(lowered.Problem, Is.Null);
        document.Keep(lowered);
        return lowered.Text!.Text;
    }

    private static string Tree(SceneDocument document) => string.Join(' ', document.Scenes("menu.xs")[0].Roots.Select(Of));
    private static string Of(LiveNode n) => $"{n.Key:x}{(n.Name is { } name ? ":" + name : "")}{(n.Children.Count > 0 ? $"[{string.Join(' ', n.Children.Select(Of))}]" : "")}";

    [Test]
    public void EveryActIsInTheSourceItIsWrittenTo()
    {
        SceneDocument document = Of();
        uint button = document.NewKey(), row = document.NewKey(), inside = document.NewKey();
        uint page = document.NewPage(document.Scenes("menu.xs")[0].Find(1)!);
        Do(document, new PlaceWidget(button, ScenePalette.EntryOf(ScenePalette.Button, 1), 0, 2));
        Do(document, new PlaceWidget(row, ScenePalette.EntryOf(ScenePalette.Row, 1), 0, None));
        Do(document, new PlaceWidget(inside, ScenePalette.EntryOf(ScenePalette.Label, 2), row, None));
        Do(document, new MoveWidget(row, 0, 1));
        Do(document, new CopyWidget(1, page), new PutMember(1 ^ page, "ui.Position(float2(3, 4))"));
        Do(document, new SetField(0, "Box", ["minSize", "padding"], 0, [320, 100]));
        Do(document, new RemoveWidget(2));
        Assert.That(Tree(document), Is.EqualTo($"0:Board[{row:x}[{inside:x}] 1:Quit {1 ^ page:x} {button:x}]"));

        string text = Lowered(document);
        Assert.That(text, Does.Contain("using ui.theme;"));
        Assert.That(text, Does.Contain("ui.Box(minSize: float2(320, 100), padding: 8);"), "only the number that changed");
        Assert.That(text.Split("// The way out.").Length, Is.EqualTo(3), "a copy has the comment of its original");
        Assert.That(text.Split("Quit {").Length, Is.EqualTo(2), "a copy has no name");
        Assert.That(LiveScene.Read(text)[0].Says(document.Scenes("menu.xs")[0]), Is.True);
    }

    [Test]
    public void AWidgetBringsWhatItsFileHasToSay()
    {
        SceneDocument document = Of(Text + """

            void Frame()
            {
                ui.HandleInput();
                ui.Layout();
            }
            """);
        foreach (uint what in new[] { 16u, 11u, ScenePalette.Dropdown })
        {
            List<uint> keys = [];
            Do(document, [.. ScenePalette.Parts(what, 1).Select(part =>
            {
                keys.Add(document.NewKey());
                return new PlaceWidget(keys[^1], part.Entry, part.Into < 0 ? 0 : keys[part.Into], None);
            })]);
        }

        string text = Lowered(document);
        Assert.That(text, Does.Contain("numbers.NumberField").And.Contain("menu.Item").And.Contain("using ui.menu as menu;"));
        Assert.That(text, Does.Contain("""
                ui.HandleInput();
                menu.HandleInput();
                fields.HandleInput();
                numbers.HandleInput();
                slider.HandleInput();
                controls.HandleInput();
                numbers.Layout();
                ui.Layout();
            """.ReplaceLineEndings("\n")));
        Assert.That(text.Split("using ui.slider").Length, Is.EqualTo(2), "once each");
    }

    [Test]
    public void AModuleIsCalledWhatTheFileCallsIt()
    {
        SceneDocument document = Of("using ui.slider as bars;\nusing my.things as menu;\n" + Text);
        Do(document, new PlaceWidget(document.NewKey(), ScenePalette.Parts(13, 1)[0].Entry, 0, None));
        Do(document, new PlaceWidget(document.NewKey(), ScenePalette.Parts(ScenePalette.Dropdown, 1)[0].Entry, 0, None));
        Assert.That(Lowered(document), Does.Contain("bars.SwitchBox").And.Contain("menuKit.Dropdown").And.Contain("using ui.menu as menuKit;"));
    }

    [Test]
    public void AFieldIsWrittenAsCodeWhateverStoodThere()
    {
        SceneDocument document = Of();
        string[] stack = ["direction", "gap", "align"];
        Do(document, new SetArgument(0, "Box", ["minSize", "padding"], 1, "Edge * 2", "ui.Box()"));
        Do(document, new SetArgument(0, "Box", ["minSize", "padding"], 1, "12", "ui.Box()"));
        Do(document, new SetArgument(2, "Stack", stack, 1, "4", "ui.Stack(direction: ui.Vertical, gap: 4)"));
        Do(document, new SetArgument(2, "Stack", stack, 2, "ui.Stretch", "ui.Stack()"));
        Do(document, new PutMember(1, "text.makeText(\"Leave\", 20)", "buttonText", "Text"), new NameWidget(1, "Exit"));
        string text = Lowered(document);
        Assert.That(text, Does.Contain("ui.Box(minSize: float2(200, 100), padding: 12);"));
        Assert.That(text, Does.Contain("ui.Stack(direction: ui.Vertical, gap: 4, align: ui.Stretch);"));
        Assert.That(text, Does.Contain("ui.Button Exit { text.makeText(\"Leave\", 20); }"));
        Assert.That(document.Do(99, "menu.xs", "Menu", [new NameWidget(1, "Board")], out string? refused), Is.Null);
        Assert.That(refused, Does.Contain("already has"));
    }

    [Test]
    public void EditsMadeWhileItIsWrittenAreTheNextOnes()
    {
        SceneDocument document = Of();
        SceneStep first = Do(document, new RemoveWidget(2));
        var work = document.Lowering("menu.xs");
        Do(document, new RemoveWidget(1));
        SceneLowered saved = work();
        document.Keep(saved);
        document.WrittenIs(saved.Step);
        Assert.That(saved.Step, Is.SameAs(first));
        Assert.That(saved.Text!.Text, Does.Contain("Quit").And.Not.Contain("ui.Row"));
        Assert.That(document.Unwritten, Is.EqualTo(new[] { "menu.xs" }), "one is still to be saved");
        Assert.That(Lowered(document), Does.Not.Contain("Quit"));
    }

    [Test]
    public void UndoGoesBackAcrossASaveAndTheTextFollows()
    {
        SceneDocument document = Of();
        Do(document, new RemoveWidget(2));
        SceneLowered saved = document.Lowering("menu.xs")();
        document.Keep(saved);
        document.WrittenIs(saved.Step);
        Assert.That(document.Unwritten, Is.Empty);
        document.Undo();
        Assert.That(Tree(document), Is.EqualTo("0:Board[1:Quit 2]"));
        Assert.That(document.Unwritten, Is.Not.Empty);
        Assert.That(Lowered(document), Is.EqualTo(Text));
        document.Redo();
        Assert.That(document.Unwritten, Is.Empty, "it is as saved again");
        document.Undo();
        Do(document, new RemoveWidget(1));
        Assert.That(document.CanRedo, Is.False);
        Assert.That(Lowered(document), Does.Contain("ui.Row").And.Not.Contain("Quit"));
    }

    [Test]
    public void AnActIsOneStepAndOneOfTheSameGroupJoinsIt()
    {
        SceneDocument document = Of();
        for (int x = 201; x < 210; x++)
            Assert.That(document.Do(7, "menu.xs", "Menu", [new SetField(0, "Box", ["minSize", "padding"], 0, [x, 100])], out _), Is.Not.Null);
        Assert.That(Lowered(document), Does.Contain("float2(209, 100)"));
        document.Undo();
        Assert.That(document.CanUndo, Is.False);
        Assert.That(Lowered(document), Is.EqualTo(Text));
    }

    [Test]
    public void TheStepsNotWrittenYetAreCountedAndUndoneOnesAreNot()
    {
        SceneDocument document = Of();
        Assert.That(document.Waiting, Is.Zero);
        Do(document, new RemoveWidget(2));
        Do(document, new RemoveWidget(1));
        Assert.That(document.Waiting, Is.EqualTo(2));
        document.Undo();
        Assert.That(document.Waiting, Is.EqualTo(1));
        SceneLowered saved = document.Lowering("menu.xs")();
        document.Keep(saved);
        document.WrittenIs(saved.Step);
        Assert.That(document.Waiting, Is.Zero);
        document.Undo();
        Assert.That(document.Waiting, Is.EqualTo(1), "the text has it still");
    }

    [Test]
    public void ASourceThatWouldntReadBackIsNotGivenAndTheEditsStay()
    {
        SceneDocument document = Of();
        Do(document, new RemoveWidget(2));
        Do(document, new PutMember(1, "ui.Style(1); } ui.Row { ui.Style(2)"));
        SceneLowered lowered = document.Lowering("menu.xs")();
        Assert.That(lowered.Text, Is.Null);
        Assert.That(lowered.Problem, Is.Not.Null.And.Not.Empty);
        Assert.That((document.Waiting, document.Written("menu.xs").Text), Is.EqualTo((2, Text)));
        document.Undo();
        Assert.That(Lowered(document), Does.Not.Contain("ui.Row"), "without the bad one it is written");
    }

    [Test]
    public void WhatCantBeDoneIsRefusedAndLeavesItAsItWas()
    {
        SceneDocument document = Of();
        string? Refused(SceneChange change) => document.Do(1, "menu.xs", "Menu", [change], out string? refused) is null ? refused : null;
        Assert.That(Refused(new MoveWidget(0, 1, None)), Does.Contain("inside itself"));
        Assert.That(Refused(new RemoveWidget(50)), Is.Not.Null);
        Assert.That(Refused(new SetField(1, "Text", ["size"], 0, [5])), Does.Contain("function"), "buttonText works its Text out");
        Assert.That((document.CanUndo, Tree(document)), Is.EqualTo((false, "0:Board[1:Quit 2]")));
    }

    [Test]
    public void AHandEditOfValuesKeepsWhatIsntWrittenYet()
    {
        SceneDocument document = Of();
        Do(document, new RemoveWidget(2));
        document.WrittenIs(document.Now("menu.xs"));
        uint button = document.NewKey();
        Do(document, new PlaceWidget(button, ScenePalette.Button, 0, None));
        string byHand = Text.Replace("        ui.Row { }\n", "").Replace("\"Quit\"", "\"Leave\"");
        Assert.That(document.TextIs("menu.xs", byHand), Is.True);
        Assert.That(document.Unwritten, Is.Not.Empty);
        Assert.That(Lowered(document), Does.Contain("Leave").And.Contain("\"Button\""));
        Assert.That(document.Undo(), Is.Not.Null);
        Assert.That(document.Unwritten, Is.Empty);
        Assert.That(document.CanUndo, Is.False, "the text the step before was done to is gone");
    }

    [Test]
    public void AHandEditOfTheEntitiesIsNotTakenOver()
    {
        SceneDocument document = Of();
        Do(document, new RemoveWidget(2));
        Assert.That(document.TextIs("menu.xs", Text.Replace("ui.Row { }", "ui.Row { } ui.Row { }")), Is.False);
        Assert.That(document.TextIs("menu.xs", "scene Menu {"), Is.False);
        Assert.That(Tree(document), Is.EqualTo("0:Board[1:Quit]"), "nothing is lost");
        document.Undo();
        Assert.That(document.TextIs("menu.xs", Text.Replace("Quit\"", "Leave\"")), Is.True);
    }
}
