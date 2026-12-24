using System.Linq;
using System.Collections.Generic;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A new Spine stack's file names its module and its parts after it; a move (<see cref="SpineMove"/>) rewrites the
/// moved module's line, every using of it, and its generated names while they are still the first ones.
/// </summary>
[TestFixture]
public sealed class SpineNewStackTests
{
    private const string Spine = ShaderProjects.SpineRoot;

    private static SpineMove Move(string from, string to, bool folder = false) => SpineMove.Between($"{Spine}/{from}", $"{Spine}/{to}", folder)!.Value;

    [Test]
    public void ANewStackIsItsModule()
    {
        string text = SpineNewStack.Text("learn.new_stack_2");
        Assert.That(text, Does.StartWith("module learn.new_stack_2;\n"));
        Assert.That(text, Does.Contain("singleton NewStack2 : Screen"));
        Assert.That(text, Does.Contain("colour NewStack2Look(NewStack2, Pixel px)"));
    }

    /// <summary>The IDE's UI section writes into it, so it has a scene, and what it adds to one is in use.</summary>
    [Test]
    public void ANewScreenHasASceneToAddTo()
    {
        string text = SpineNewStack.Screen("learn.new_screen_2");
        Assert.That(text, Does.StartWith("module learn.new_screen_2;\n"));
        Assert.That(XSlang.Frames.FrameParser.ParseFile("new_screen_2.xs", text).Items.OfType<XSlang.Frames.SceneBlockItem>().Single().Nodes.Count(), Is.EqualTo(1));
        Assert.That(XSlang.Frames.SceneEdit.Prefix(text, "ui.ui2d"), Is.EqualTo("ui."));
        Assert.That(XSlang.Frames.SceneEdit.Prefix(text, "ui.theme"), Is.EqualTo(""));
    }

    [Test]
    public void ARenameMovesTheModuleLine() =>
        Assert.That(Move("learn/a", "learn/orbit").Rewrite("// a\nmodule learn.a;\nusing learn.a_b;\n"),
            Is.EqualTo("// a\nmodule learn.orbit;\nusing learn.a_b;\n"));

    [Test]
    public void AModuleNamedOtherwiseIsLeft() =>
        Assert.That(Move("learn/a", "learn/b").Rewrite("module learn.other;\n"), Is.EqualTo("module learn.other;\n"));

    [Test]
    public void ItsUsersFollowIt() =>
        Assert.That(Move("learn/a", "misc/b").Rewrite("module learn.c;\nusing engine.item;\nusing learn.a;\nusing learn.a as alpha;\nusing learn.ab;\n// using learn.a;\n"),
            Is.EqualTo("module learn.c;\nusing engine.item;\nusing misc.b;\nusing misc.b as alpha;\nusing learn.ab;\n// using learn.a;\n"));

    [Test]
    public void AFolderMovesEveryModuleUnderIt()
    {
        SpineMove move = Move("learn/parts", "learn/bits", folder: true);
        Assert.That(move.Rewrite("module learn.parts.x;\nusing learn.parts.y.z;\nusing learn.parts;\n"),
            Is.EqualTo("module learn.bits.x;\nusing learn.bits.y.z;\nusing learn.parts;\n"));
        Assert.That(move.MapFile("learn/parts/y.xs"), Is.EqualTo("learn/bits/y.xs"));
        Assert.That(move.MapFile("learn/parts.xs"), Is.Null);
    }

    [Test]
    public void APackageFolderMovesItsManifestAndItsUsers()
    {
        SpineMove move = Move("learn", "school", folder: true);
        Assert.That(move.RewriteManifest("package learn;\nuses engine, ui;\n"), Is.EqualTo("package school;\nuses engine, ui;\n"));
        Assert.That(move.RewriteManifest("package misc; // learn\nuses engine, learn.rich_text,\n  learner;\n"),
            Is.EqualTo("package misc; // learn\nuses engine, school.rich_text,\n  learner;\n"));
        Assert.That(Move("learn/a", "learn/b").RewriteManifest("package learn.a;\n"), Is.EqualTo("package learn.a;\n"));
    }

    [Test]
    public void AModulesMoveNamesThePlanNamesItRenamed()
    {
        Assert.That(Move("learn/new_stack_2", "learn/orbit").Renames(), Is.EquivalentTo(new Dictionary<string, string>
        {
            ["NewStack2"] = "Orbit", ["NewStack2Look"] = "OrbitLook",
        }));
        Assert.That(Move("learn", "school", folder: true).Renames(), Is.Empty);
        Assert.That(Move("learn/orbit", "misc/orbit").Renames(), Is.Empty);
    }

    [Test]
    public void ANewStacksNamesFollowItsFirstRename()
    {
        string moved = Move("learn/new_stack_2", "learn/orbit").Rewrite(SpineNewStack.Text("learn.new_stack_2"));
        Assert.That(moved, Is.EqualTo(SpineNewStack.Text("learn.orbit")));
    }

    [Test]
    public void NamesChangedSinceAreLeft()
    {
        string own = SpineNewStack.Text("learn.new_stack").Replace("NewStack", "Ball");
        string moved = Move("learn/new_stack", "learn/orbit").Rewrite(own);
        Assert.That(moved, Does.Contain("singleton Ball : Screen"));
        Assert.That(moved, Does.Contain("colour BallLook("));
    }

    [Test]
    public void AUserTakesTheNewTag() =>
        Assert.That(Move("learn/new_stack", "learn/orbit").Rewrite("module learn.c;\nusing learn.new_stack;\nvoid s(NewStack) {}\n"),
            Is.EqualTo("module learn.c;\nusing learn.orbit;\nvoid s(Orbit) {}\n"));

    [Test]
    public void ATakenNameIsLeft() =>
        Assert.That(Move("learn/new_stack", "learn/orbit").Rewrite("module learn.c;\nusing learn.new_stack;\nsingleton Orbit : Screen { }\nvoid s(NewStack) {}\n"),
            Does.Contain("void s(NewStack)"));
}
