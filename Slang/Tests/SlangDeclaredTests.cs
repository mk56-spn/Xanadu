using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>A value, at any scope, is coloured where a name means it, never where a field of the same name stands.</summary>
[TestFixture]
public sealed class SlangDeclaredTests
{
    private static readonly HashSet<string> None = [];

    private static readonly string[] Code =
    [
        "[Default(0.4)] uniform float spread;",
        "struct Emitter",
        "{",
        "    float spread;",
        "};",
        "float f(Emitter e)",
        "{",
        "    e.spread = spread;",
        "    float speed = 1;",
        "    return speed;",
        "}",
    ];

    /// <summary>The columns of line <paramref name="line"/> marked as a value.</summary>
    private static List<int> Variables(SlangDeclared declared, IReadOnlyList<string> lines, int line) =>
        [.. declared.Mark(line, SlangSyntax.Tokens(lines[line], None, None, code: declared)).Where(t => t.Kind == TokenKind.Variable).Select(t => t.Start)];

    [Test]
    public void AFieldOfTheGlobalsNameIsNotTheGlobal()
    {
        SlangDeclared declared = SlangDeclared.Find(Code);
        Assert.That(Variables(declared, Code, 0), Is.EqualTo(new[] { 29 }));
        Assert.That(Variables(declared, Code, 3), Is.Empty);
        // e.spread is the field; e is the parameter and the spread it is given is the global, one tone.
        Assert.That(Variables(declared, Code, 5), Is.EqualTo(new[] { 16 }));
        Assert.That(Variables(declared, Code, 7), Is.EqualTo(new[] { 4, 15 }));
        Assert.That(Variables(declared, Code, 8), Is.EqualTo(new[] { 10 }));
    }

    [Test]
    public void AnotherFilesGlobalAndThisFilesLocalOfTheSameNameShareTheTone()
    {
        string[] look = ["float g() { return speed + other; }", "float h() { float other = 2; return other; }"];
        SlangDeclared declared = SlangDeclared.Find(look, ["uniform float speed;", "uniform float other;"]);
        Assert.That(Variables(declared, look, 0), Is.EqualTo(new[] { 19, 27 }));
        Assert.That(Variables(declared, look, 1), Is.EqualTo(new[] { 18, 36 }));
    }

    [Test]
    public void AFieldUsedBareInItsOwnMethodIsAMember()
    {
        string[] look =
        [
            "struct Ring",
            "{",
            "    float radius;",
            "    float width;",
            "    float local(float2 p) { return abs(length(p) - radius) - width; }",
            "    __init(float width) { this.width = width; radius = 1; }",
            "};",
            "float radius(float2 p) { return length(p); }",
        ];
        SlangDeclared declared = SlangDeclared.Find(look);
        List<int> Members(int line) =>
            [.. declared.Mark(line, SlangSyntax.Tokens(look[line], None, None, code: declared)).Where(t => t.Kind == TokenKind.Member).Select(t => t.Start)];

        Assert.That(Members(2), Is.EqualTo(new[] { 10 }));
        Assert.That(Members(4), Is.EqualTo(new[] { look[4].IndexOf("radius"), look[4].IndexOf("width;") }));
        // The parameter width is not the field; this.width is a member after a dot anyway; radius bare is the field.
        Assert.That(Members(5), Is.EqualTo(new[] { look[5].IndexOf(".width") + 1, look[5].IndexOf("radius") }));
        Assert.That(Members(7), Is.Empty);
    }
}
