using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>XSlang's words in the editor: keywords where the grammar puts them, ordinary names elsewhere, and never mistaken for a declaration.</summary>
[TestFixture]
public sealed class XsWordsTests
{
    private static readonly HashSet<string> None = [];

    private static TokenKind KindOf(string line, string word, int nth = 0) =>
        SlangSyntax.Tokens(line, None, None, xslang: true).Where(token => line[token.Start..token.End] == word).ElementAt(nth).Kind;

    [TestCase("raster grid(31, 17) of corner", "grid")]
    [TestCase("raster grid(31, 17) of corner", "of")]
    [TestCase("raster 4 corners of corner as strip", "corners")]
    [TestCase("raster 4 corners of corner as strip", "strip")]
    [TestCase("merge look(f, n) into frame with blend add;", "frame")]
    [TestCase("merge look(f, n) into frame with blend add;", "blend")]
    [TestCase("add s to e;", "add")]
    [TestCase("add s to e;", "to")]
    [TestCase("if (e is none) return;", "none")]
    [TestCase("system move in Sim each entity e (inout Spark s) with Fountain", "entity")]
    [TestCase("system move each row k (in Dot d) in dots", "row")]
    [TestCase("system bear in Sim each i < births.due max COUNT reads births", "max")]
    [TestCase("system expand each i in chunkCount groups of 64", "groups")]
    [TestCase("system ordered each k given by host reads placed", "host")]
    [TestCase("system star launch grid(8, 6) cell c count starsIn(c) each meshlet m (13 corners, 12 triangles)", "cell")]
    [TestCase("system star launch grid(8, 6) cell c count starsIn(c) each meshlet m (13 corners, 12 triangles)", "count")]
    [TestCase("system star launch grid(8, 6) cell c count starsIn(c) each meshlet m (13 corners, 12 triangles)", "triangles")]
    [TestCase("query living = entity with Spark max COUNT;", "entity")]
    public void AWordIsAKeywordWhereTheGrammarPutsIt(string line, string word) =>
        Assert.That(KindOf(line, word), Is.EqualTo(TokenKind.Keyword));

    [TestCase("float frame = count + row;", "frame")]
    [TestCase("float frame = count + row;", "count")]
    [TestCase("float frame = count + row;", "row")]
    [TestCase("float2 to = lerp(from, to, t);", "from")]
    [TestCase("float4 grid = max(a, b);", "grid")]
    public void ElsewhereItIsAnOrdinaryName(string line, string word) =>
        Assert.That(KindOf(line, word), Is.Not.EqualTo(TokenKind.Keyword));

    [Test]
    public void ASystemsNameIsColouredAsAFunction() =>
        Assert.That(KindOf("system bent each n < 9", "bent"), Is.EqualTo(TokenKind.Function));

    [TestCase("system simulate after clearLive each i < n", "clearLive")]
    [TestCase("system draw after clear, fill each i < n", "fill")]
    public void ASystemNamedAfterAfterIsColouredAsAFunction(string line, string word) =>
        Assert.That(KindOf(line, word), Is.EqualTo(TokenKind.Function));

    [TestCase("list Particle particles[Capacity];", "Capacity")]
    [TestCase("float4 a = effects[start + a];", "start")]
    public void AnIndexOrASizeIsNotAnAttribute(string line, string word) =>
        Assert.That(KindOf(line, word), Is.Not.AnyOf(TokenKind.Attribute, TokenKind.LibraryAttribute));

    [Test]
    public void AnAttributeAfterAnotherIsStillOne() =>
        Assert.That(KindOf("[Opaque] [OrderDepth] system prepass", "[OrderDepth"), Is.EqualTo(TokenKind.Attribute));

    [Test]
    public void ANameAfterAStatementWordIsUsedNotDeclared()
    {
        string[] lines =
        [
            "image float4 shown;",
            "system paint each pixel px in shown",
            "{",
            "    ItemVertex corner(uint k) { return item.corner(k); }",
            "    raster grid(4, 4) of corner",
            "    each fragment ItemInput f",
            "    {",
            "        merge look(f) into frame;",
            "    }",
            "}",
            "float4 look(ItemInput i) { return 1; }",
            "present(shown);",
        ];

        Assert.That(SlangUnused.Find(lines).Select(faded => lines[faded.Line][faded.Column..(faded.Column + faded.Length)]),
            Has.None.AnyOf("look", "frame", "grid"));
    }
}
