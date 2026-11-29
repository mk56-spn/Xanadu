using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

[TestFixture]
public class StackFilesTests
{
    [Test]
    public void AStackHoldsItsFoldersFilesAndOwnsThem()
    {
        string root = Directory.CreateTempSubdirectory("stack").FullName;
        try
        {
            string stack = Path.Combine(root, "game");
            ShaderStack.Write(stack, [new StackFile("game.slang", "a"), new StackFile("cards/rules.slang", "b")]);

            Assert.That(ShaderStack.Read(stack).Select(file => file.Name), Is.EqualTo(new[] { "cards/rules.slang", "game.slang" }));
            Assert.That(ShaderStack.Under(root), Is.EqualTo(new[] { stack }));

            ShaderStack.Write(stack, [new StackFile("game.slang", "a")]);
            Assert.That(Directory.Exists(Path.Combine(stack, "cards")), Is.False);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void AnotherFilesTypesAreTypesHere() =>
        Assert.That(SlangDeclared.Find(["Card held;"], ["struct Card { uint kind; };"]).Types, Does.Contain("Card"));

    [Test]
    public void AnotherFilesStructCompletesItsMembers()
    {
        SlangShaders.LibraryPath = ShippedLibrary.Path;
        SlangCompletions completions = SlangCompletions.FromSources(ShippedLibrary.Sources, ShaderConstants.FromSources(ShippedLibrary.Sources));
        string[] lines = ["void play()", "{", "    Card held;", "    held.", "}", "struct Card { uint kind; float2 corner; };"];

        var found = completions.At("    held.", lines, out _, 3);

        Assert.That(found!.Select(c => c.Name), Does.Contain("kind").And.Contain("corner"));
    }
}
