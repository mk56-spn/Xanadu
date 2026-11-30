using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

[TestFixture]
public sealed class SlangUsagesTests
{
    [Test]
    public void LocalStaysInsideItsOwnFunction()
    {
        string[] lines =
        [
            "float a() { float x = 1; return x + x; }",
            "float b() { float x = 2; return x; }",
        ];

        var found = SlangUsages.Find(lines, 0, 18);
        Assert.That(found, Is.Not.Null);
        Assert.That(found!.Value.Name, Is.EqualTo("x"));
        Assert.That(found.Value.Places.Select(p => (p.Line, p.Column, p.IsDeclaration)),
            Is.EqualTo(new[] { (0, 18, true), (0, 32, false), (0, 36, false) }));
    }

    [Test]
    public void TopLevelSymbolFindsCrossFileUsagesAndSkipsShadowing()
    {
        string[] fileA =
        [
            "uniform float speed;",
            "float a() { return speed; }",
            "float b() { float speed = 1; return speed; }",
        ];
        string[] fileB =
        [
            "float4 shade() { return float4(speed); }",
        ];

        var found = SlangUsages.Find([fileA, fileB], 0, 0, 14);
        Assert.That(found, Is.Not.Null);
        Assert.That(found!.Value.Places, Is.EqualTo(new[]
        {
            new SymbolUsage(0, 0, 14, true),
            new SymbolUsage(0, 1, 19, false),
            new SymbolUsage(1, 0, 31, false),
        }));
    }

    [Test]
    public void StructFieldFindsDeclarationAndMemberUsesAcrossFiles()
    {
        string[] fileA = ["struct State { float2 light; };"];
        string[] fileB = ["float a(State s) { float light = 1; return s.light.x + light; }"];

        var found = SlangUsages.Find([fileA, fileB], 1, 0, 46);
        Assert.That(found, Is.Not.Null);
        Assert.That(found!.Value.Places, Is.EqualTo(new[]
        {
            new SymbolUsage(0, 0, 22, true),
            new SymbolUsage(1, 0, 45, false),
        }));
    }

    [Test]
    public void ExternalLibraryNameFindsAllUses()
    {
        string[] lines =
        [
            "float4 shade() {",
            "    let a = Circle(10);",
            "    // Circle in comment",
            "    let b = Circle(20);",
            "}",
        ];

        var found = SlangUsages.Find(lines, 1, 14);
        Assert.That(found, Is.Not.Null);
        Assert.That(found!.Value.Name, Is.EqualTo("Circle"));
        Assert.That(found.Value.Places.Select(p => p.Line), Is.EqualTo(new[] { 1, 3 }));
    }

    [Test]
    public void KeywordsAndCommentsReturnNull()
    {
        string[] lines = ["float a() { return 1; } // hello"];
        Assert.That(SlangUsages.Find(lines, 0, 14), Is.Null);
        Assert.That(SlangUsages.Find(lines, 0, 29), Is.Null);
    }
}
