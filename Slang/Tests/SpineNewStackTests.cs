using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>A new Spine stack's file names its module and its parts after it; a rename moves only its module line.</summary>
[TestFixture]
public sealed class SpineNewStackTests
{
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
        Assert.That(SpineNewStack.Renamed("// a\nmodule learn.a;\nuse learn.a_b;\n", "learn.a", "learn.orbit"),
            Is.EqualTo("// a\nmodule learn.orbit;\nuse learn.a_b;\n"));

    [Test]
    public void AModuleNamedOtherwiseIsLeft() =>
        Assert.That(SpineNewStack.Renamed("module learn.other;\n", "learn.a", "learn.b"), Is.EqualTo("module learn.other;\n"));
}
