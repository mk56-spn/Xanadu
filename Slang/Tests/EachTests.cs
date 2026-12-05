using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>
/// <c>[Each]</c> and <c>[Draw(each:)]</c> lower to a pass and a draw over a list's things; the doc shaders compile.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class EachTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private const string Sparks = """
        struct Spark { float2 position; };
        [Size(300)] List<Spark> sparks;

        """;

    [Test]
    public void AnEachReadsItsThingAndWritesItBack()
    {
        string lowered = BuildEach.Lower("""
            struct Dot { float2 at; };
            [Size(COUNT)] List<Dot> dots;
            [Each]
            void move(inout Dot d, uint place) { d.at += place; }
            void graph() { move(); }
            """);

        Assert.That(lowered, Does.Contain("void moveEach(inout Dot d, uint place)"));
        Assert.That(lowered, Does.Contain("[Pass(over: COUNT)]\nvoid move(uint index)"));
        Assert.That(lowered, Does.Contain("Dot d = dots[index];"));
        Assert.That(lowered, Does.Contain("moveEach(d, index);"));
        Assert.That(lowered, Does.Contain("dots[index] = d;"));
    }

    [Test]
    public void AnEachDrawIsACopyForEveryThing()
    {
        string lowered = BuildEach.Lower(Sparks + """
            [Draw(each: sparks, shade: look, blend: add)]
            ItemVertex speck(Spark s, ItemVertex v) { return v; }
            void graph() { speck(frame); }
            """);

        Assert.That(lowered, Does.Contain("[Draw(shade: look, blend: add, copies: 300)]\nItemVertex speck(ItemVertex v)"));
        Assert.That(lowered, Does.Contain("return speckEach(sparks[copy], v);"));
    }

    [Test]
    public void LinesStayWhereTheyWere()
    {
        string source = Sparks + "[Each]\nvoid move(inout Spark s) { }\n[Draw(each: sparks,\n shade: look)]\nItemVertex speck(Spark s, ItemVertex v) { return v; }\nint after;\nvoid graph() { move(); speck(frame); }\n";
        string lowered = BuildEach.Lower(source);

        int line(string text) => text[..text.IndexOf("int after;", System.StringComparison.Ordinal)].Split('\n').Length;
        Assert.That(line(lowered), Is.EqualTo(line(source)));
    }

    [Test]
    public void AThingTwoListsHoldIsNamed()
    {
        var problem = Assert.Throws<BuildProblem>(() => BuildEach.Lower("""
            struct Dot { float2 at; };
            [Size(4)] List<Dot> a;
            [Size(4)] List<Dot> b;
            [Each] void move(inout Dot d) { }
            """))!;

        Assert.That(problem.Message, Does.Contain("[Each(a)]"));
    }

    /// <summary>Every doc shader's folder.</summary>
    private static string[] DocStacks() =>
        [.. Directory.GetDirectories(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ShippedLibrary.Path)!)!, "DocShaders"), "*", SearchOption.AllDirectories)
            .Where(folder => Directory.GetFiles(folder, "*.slang").Length + Directory.GetFiles(folder, "*.xs").Length > 0)
            .Order()];

    [TestCaseSource(nameof(DocStacks))]
    public void DocShadersCompile(string folder) =>
        Assert.That(ShippedEffectsTests.Compile(folder).Spirv.Length, Is.GreaterThan(20));
}
