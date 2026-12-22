using NUnit.Framework;

namespace XSlang.Tests;

/// <summary>Where a name leads, across modules read as outlines: the line and column it has in the module's own text.</summary>
public sealed class DefinitionTests
{
    private const string Shapes = """
        module test.shapes;
        /// How big.
        public component Radius { float value; };
        public struct Row { float2 at; float size; };
        public Row row(uint k)
        {
            Row made;
            made.at = 0;
            return made;
        } public uint Sides(uint n) { return n; }
        public uint pick(uint a) { return a; }
        public uint pick(uint a, uint b, uint c = 0) { return a + b; }
        """;

    private const string Other = """
        module test.other;
        public struct Row { float weight; float size; };
        """;

    private const string Code = """
        using test.shapes as shapes;
        using test.other as other;
        struct Mine { float size; }
        float A(shapes.Row r, other.Row o) { return r.size + o.size; }
        float B() { return shapes.row(1).size + float(shapes.Sides(3)); }
        uint C() { return shapes.pick(1) + shapes.pick(1, 2); }
        shapes.Radius D() { return shapes.Radius(value: 2); }
        float E() { return unheard().size; }
        """;

    private static readonly string[] Texts = [Code, Shapes, Other];

    private static Names Read() => Names.Of([Code], [ModuleOutline.Of(Shapes), ModuleOutline.Of(Other)]);

    /// <summary>What the <paramref name="nth"/> <paramref name="word"/> on a line of the code leads to: each target as its file, line and the text there.</summary>
    private static string[] Targets(int line, string word, int nth = 0)
    {
        string text = Code.Split('\n')[line];
        int column = -1;
        for (int k = 0; k <= nth; k++)
            column = text.IndexOf(word, column + 1, StringComparison.Ordinal);
        return [.. Read().DefinitionAt(0, line, column)!.Targets.Select(to => $"{to.File}:{to.Line} {Texts[to.File].Split('\n')[to.Line][to.Column..].Split(' ', '(', ';')[0]}")];
    }

    [Test]
    public void AnOutlineKeepsEveryPlace()
    {
        string outline = ModuleOutline.Of(Shapes);
        Assert.That(outline, Does.Not.Contain("made"));
        Assert.That(outline.Split('\n').Select(line => line.Length), Has.Exactly(Shapes.Split('\n').Length).Items);
        Assert.That(outline.Split('\n')[9].IndexOf("Sides", StringComparison.Ordinal), Is.EqualTo(Shapes.Split('\n')[9].IndexOf("Sides", StringComparison.Ordinal)));
    }

    [Test]
    public void ANameThroughAnAliasLeadsToItsModule()
    {
        Assert.That(Targets(3, "Row"), Is.EqualTo(new[] { "1:3 Row" }));
        Assert.That(Targets(3, "Row", 1), Is.EqualTo(new[] { "2:1 Row" }));
        Assert.That(Targets(4, "Sides"), Is.EqualTo(new[] { "1:9 Sides" }), "after a body on the line above it");
    }

    [Test]
    public void AFieldIsItsOwnTypes()
    {
        Assert.That(Targets(3, "size"), Is.EqualTo(new[] { "1:3 size" }));
        Assert.That(Targets(3, "size", 1), Is.EqualTo(new[] { "2:1 size" }));
        Assert.That(Targets(4, "size"), Is.EqualTo(new[] { "1:3 size" }), "of what a function returns");
        Assert.That(Targets(6, "value"), Is.EqualTo(new[] { "1:2 value" }), "a named argument");
    }

    [Test]
    public void AUsingsModuleLeadsToItsFile()
    {
        Assert.That(Targets(0, "test"), Is.EqualTo(new[] { "1:0 shapes" }));
        Assert.That(Targets(0, "shapes"), Is.EqualTo(new[] { "1:0 shapes" }));
        Assert.That(Targets(4, "shapes"), Is.EqualTo(new[] { "0:0 shapes" }), "an alias where it is used is its using's");
    }

    [Test]
    public void ACallLeadsToTheOverloadsThatTakeItsArguments()
    {
        Assert.That(Targets(5, "pick"), Is.EqualTo(new[] { "1:10 pick" }));
        Assert.That(Targets(5, "pick", 1), Is.EqualTo(new[] { "1:11 pick" }));
    }

    [Test]
    public void AMemberOfAnUnknownTypeMayBeAnyStructs() => Assert.That(Targets(7, "size"), Has.Length.EqualTo(3));

    [Test]
    public void ADeclarationsUsesAreItsOwn()
    {
        Names names = Read();
        Definition size = names.DefinitionAt(0, 3, Code.Split('\n')[3].IndexOf("size", StringComparison.Ordinal))!;
        Assert.That(size.Declares, Is.False);
        Assert.That(names.UsesOf(size.Targets[0]).Select(use => (use.At.Line, use.Sure)), Is.EqualTo(new[] { (3, true), (4, true), (7, false) }));
        Assert.That(names.UsesOf(names.DefinitionAt(1, 0, 12)!.Targets[0]).Select(use => use.At.Line), Is.EqualTo(new[] { 0 }), "a module's are the files that use it");
    }

    [Test]
    public void AValuesTypeIsFound() =>
        Assert.That(Read().TypeAt(0, 3, Code.Split('\n')[3].IndexOf("r.size", StringComparison.Ordinal)), Is.EqualTo(new Place(1, 3, 14)));
}
