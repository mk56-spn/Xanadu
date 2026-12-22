using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Where a name leads within one text.</summary>
[TestFixture]
public sealed class SlangDeclarationTests
{
    /// <summary>Where the name at a place is declared; null when the code doesn't declare it.</summary>
    private static (int Line, int Column)? Declaration(string[] lines, int line, int column) =>
        XSlang.Names.Of([string.Join('\n', lines)]).DefinitionAt(0, line, column) is { Targets: [var to] } ? (to.Line, to.Column) : null;

    [Test]
    public void ALocalGoesToItsOwnFunctionsDeclaration()
    {
        const string code = """
            float a() { float x = 1; return x; }
            float b() { float x = 2; return x; }
            """;

        Assert.That(Declaration(code.Split('\n'), 1, 32), Is.EqualTo((1, 18)));
    }

    [Test]
    public void AShadowedUniformGoesToTheLocal()
    {
        const string code = """
            uniform float speed;
            float a() { return speed; }
            float b() { float speed = 1; return speed; }
            """;

        string[] lines = code.Split('\n');
        Assert.That(Declaration(lines, 1, 20), Is.EqualTo((0, 14)));
        Assert.That(Declaration(lines, 2, 37), Is.EqualTo((2, 18)));
    }

    [Test]
    public void AFieldGoesToItsStruct()
    {
        const string code = """
            struct State { float2 light; };
            float a(State s) { return s.light.x; }
            """;

        string[] lines = code.Split('\n');
        Assert.That(Declaration(lines, 1, 28), Is.EqualTo((0, 22)));
        Assert.That(Declaration(lines, 1, 9), Is.EqualTo((0, 7)));
    }

    [Test]
    public void ALibraryNameHasNoDeclarationHere() =>
        Assert.That(Declaration(["float a() { return sin(1); }"], 0, 20), Is.Null);
}
