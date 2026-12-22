using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using XSlang;

namespace Xanadu.Slang.Tests;

/// <summary>What every word of a text is for the editor's colours: known for something, or a mistake, never left plain.</summary>
[TestFixture]
public sealed class SlangWordsTests
{
    private const string Shapes = """
        module test.shapes;
        public component Radius { float value; };
        public uint Sides(uint n) { return n * 2; }
        uint hidden(uint n) { return n; }
        """;

    /// <summary>Each word of <paramref name="code"/> with what it is, comments and strings whole.</summary>
    private static List<(string Word, TokenKind Kind)> Kinds(string code, params string[] modules)
    {
        string[] lines = code.Split('\n');
        var hints = new SlangHints();
        Names names = Names.Of([code], [ModuleOutline.Engine, .. modules]);
        SlangDeclared declared = SlangDeclared.Find(names);
        SlangWords words = SlangWords.Of(names, lines, hints, xslang: true, frames: true);
        return [.. lines.SelectMany((line, at) => words.Mark(at, line, declared.Mark(at,
                SlangSyntax.Tokens(line, hints.Types, hints.Namespaces, hints.Aliases, hints.Attributes, declared, hints)))
            .Select(token => (line[token.Start..token.End], token.Kind)))];
    }

    private static string[] Unknown(string code, params string[] modules) =>
        [.. Kinds(code, modules).Where(word => word.Kind == TokenKind.Unknown).Select(word => word.Word)];

    private static TokenKind KindOf(string word, string code, params string[] modules) => Kinds(code, modules).First(found => found.Word == word).Kind;

    [Test]
    public void NoWordOfARightProgramIsPlainOrUnknown()
    {
        const string code = """
            using test.shapes as shapes;
            /* A comment
               over lines */
            const uint First = 0, Second = 1;
            component Ball { float2 at; float size, spin; };
            pool Buffer rows { type: uint, rows: 64 };
            void Move(inout Ball b, in shapes.Radius r)
            {
                float a = r.value * dt, c = saturate(a);
                b.at += float2(a, c) * time;
                b.spin = shapes.Sides(Second) + First + ('a' == 97 ? 1 : 0);
            }
            void Frame() { Move(); }
            """;
        Assert.That(Kinds(code, Shapes).Where(word => word.Kind is TokenKind.Plain or TokenKind.Unknown), Is.Empty);
    }

    [TestCase("float f(float a) { return a + missing; }", "missing")]
    [TestCase("float f(float a) { return saturat(a); }", "saturat")]
    [TestCase("float f(Bal b) { return 0; }", "Bal")]
    [TestCase("struct Ball { float size; };\nfloat f(Ball b) { return b.siz; }", "siz")]
    [TestCase("component Ball { float size; };\nvoid f() { cmd.Spawn(Ball(siz: 2)); }", "siz")]
    [TestCase("using test.shapes as shapes;\nuint f() { return shapes.Side(2); }", "Side")]
    [TestCase("using test.shapes as shapes;\nuint f() { return shapes.hidden(2); }", "hidden")]
    [TestCase("using test.shapes as shapes;\nuint f() { return Sides(2); }", "Sides")]
    public void AMistakeIsUnknownAndNothingElseIs(string code, string mistake) =>
        Assert.That(Unknown(code, Shapes), Is.EqualTo(new[] { mistake }));

    [Test]
    public void AModuleOpenedWithoutANameGivesItsNamesBare() =>
        Assert.That(KindOf("Sides", "using test.shapes;\nuint f() { return Sides(2); }", Shapes), Is.EqualTo(TokenKind.Function));

    [TestCase("shapes", TokenKind.Namespace)]
    [TestCase("Radius", TokenKind.CodeType)]
    [TestCase("value", TokenKind.Member)]
    [TestCase("r", TokenKind.Variable)]
    public void AModulesNamesHaveTheirOwnColours(string word, TokenKind kind) =>
        Assert.That(KindOf(word, "using test.shapes as shapes;\nfloat f(in shapes.Radius r) { return r.value; }", Shapes), Is.EqualTo(kind));

    [Test]
    public void ACommentOverLinesIsACommentOnEach() =>
        Assert.That(Kinds("float a; /* one\ntwo\nthree */ float b;").Where(word => word.Kind == TokenKind.Comment).Select(word => word.Word),
            Is.EqualTo(new[] { "/* one", "two", "three */" }));

    [Test]
    public void WhatAnOpeningFileNamesIsUsed()
    {
        const string code = "module test.a;\nuint open() { return 1; }\nuint dead() { return 2; }";
        Assert.That(SlangUnused.Find(Names.Of([code]), code, new HashSet<string> { "open" }).Select(faded => faded.Line), Is.EqualTo(new[] { 2 }));
    }

    [Test]
    public void AParameterOfAnArrowFunctionIsItsOwn() =>
        Assert.That(Unknown("float twice(float x) => x * 2;\nfloat f() { return x; }"), Is.EqualTo(new[] { "x" }));

    [Test]
    public void ATypeParameterIsAType() =>
        Assert.That(KindOf("S", "interface IShape { float area(); };\nS same<S : IShape>(S shape) { return shape; }"), Is.EqualTo(TokenKind.CodeType));
}
