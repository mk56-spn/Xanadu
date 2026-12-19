using System.Collections.Generic;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A new Spine stack's file names its module and its parts after it; a move (<see cref="SpineMove"/>) rewrites the
/// moved module's line, every use of it, and its generated names while they are still the first ones.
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
        Assert.That(text, Does.Contain("public tag NewStack2;"));
        Assert.That(text, Does.Contain("system new_stack_2_start once"));
    }

    [Test]
    public void ARenameMovesTheModuleLine() =>
        Assert.That(Move("learn/a", "learn/orbit").Rewrite("// a\nmodule learn.a;\nuse learn.a_b;\n"),
            Is.EqualTo("// a\nmodule learn.orbit;\nuse learn.a_b;\n"));

    [Test]
    public void AModuleNamedOtherwiseIsLeft() =>
        Assert.That(Move("learn/a", "learn/b").Rewrite("module learn.other;\n"), Is.EqualTo("module learn.other;\n"));

    [Test]
    public void ItsUsersFollowIt() =>
        Assert.That(Move("learn/a", "misc/b").Rewrite("module learn.c;\nuse engine.item;\nuse learn.a;\nuse learn.a as alpha;\nuse learn.ab;\n// use learn.a;\n"),
            Is.EqualTo("module learn.c;\nuse engine.item;\nuse misc.b;\nuse misc.b as alpha;\nuse learn.ab;\n// use learn.a;\n"));

    [Test]
    public void AFolderMovesEveryModuleUnderIt()
    {
        SpineMove move = Move("learn/parts", "learn/bits", folder: true);
        Assert.That(move.Rewrite("module learn.parts.x;\nuse learn.parts.y.z;\nuse learn.parts;\n"),
            Is.EqualTo("module learn.bits.x;\nuse learn.bits.y.z;\nuse learn.parts;\n"));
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
            ["NewStack2"] = "Orbit", ["new_stack_2_start"] = "orbit_start", ["new_stack_2_look"] = "orbit_look",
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
        Assert.That(moved, Does.Contain("public tag Ball;"));
        Assert.That(moved, Does.Contain("system new_stack_start once"));
    }

    [Test]
    public void AUserTakesTheNewTag() =>
        Assert.That(Move("learn/new_stack", "learn/orbit").Rewrite("module learn.c;\nuse learn.new_stack;\nsystem s each entity e with NewStack {}\n"),
            Is.EqualTo("module learn.c;\nuse learn.orbit;\nsystem s each entity e with Orbit {}\n"));

    [Test]
    public void ATakenNameIsLeft() =>
        Assert.That(Move("learn/new_stack", "learn/orbit").Rewrite("module learn.c;\nuse learn.new_stack;\ntag Orbit;\nsystem s each entity e with NewStack {}\n"),
            Does.Contain("with NewStack"));
}
