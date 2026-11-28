using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>
/// <c>[Each]</c> and <c>[Draw(each:)]</c> lower to a pass and a draw over a list's things, and a <c>Lives</c> ages its
/// places inside the first pass over it the graph calls once (or a pass of its own); the doc shaders built on them compile.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class EachTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private const string Sparks = """
        struct Spark
        {
            float2 position;
            static Spark born(inout Birth b) { Spark s; s.position = 0; b.lasts = 2; return s; }
        };
        [Size(300)] Lives<Spark> sparks;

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
    public void TheFirstPassOverALivesAgesIt()
    {
        string lowered = BuildEach.Lower(Sparks + """
            [Each] void move(inout Spark s) { }
            [Each] void spin(inout Spark s, Life life) { }
            void graph() { move(); spin(); }
            """);

        string move = lowered[lowered.IndexOf("void move(uint index)", System.StringComparison.Ordinal)..];
        string spin = lowered[lowered.IndexOf("void spin(uint index)", System.StringComparison.Ordinal)..];
        Assert.That(move[..move.IndexOf("\n}", System.StringComparison.Ordinal)], Does.Contain("Spark.born(birth)"));
        Assert.That(spin[..spin.IndexOf("\n}", System.StringComparison.Ordinal)], Does.Not.Contain("Spark.born"));
        Assert.That(spin, Does.Contain("if (!life.alive) return;"));
        Assert.That(lowered, Does.Not.Contain("sparks_lives()"));
    }

    [Test]
    public void ALivesCalledInALoopAgesInAPassOfItsOwn()
    {
        string lowered = BuildEach.Lower(Sparks + """
            [Each] void move(inout Spark s) { }
            void graph() { for (uint k = 0; k < 3; k++) move(); }
            """);

        Assert.That(lowered, Does.Contain("void graph() { sparks_lives();"));
        Assert.That(lowered, Does.Contain("void sparks_lives(uint index)"));
    }

    [Test]
    public void AnEachDrawIsACopyForEveryThing()
    {
        string lowered = BuildEach.Lower(Sparks + """
            [Draw(each: sparks, shade: look, blend: add)]
            ItemVertex speck(Spark s, Life life, ItemVertex v) { return v; }
            void graph() { speck(frame); }
            """);

        Assert.That(lowered, Does.Contain("[Draw(shade: look, blend: add, copies: 300)]\nItemVertex speck(ItemVertex v)"));
        Assert.That(lowered, Does.Contain("return speckEach(sparks_items[copy], life, v);"));
        Assert.That(lowered, Does.Contain("void graph() { sparks_lives();"));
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

    [Test]
    public void ALivesThingSaysHowItIsBorn()
    {
        var problem = Assert.Throws<BuildProblem>(() => BuildEach.Lower("struct Spark { float2 at; };\n[Size(4)] Lives<Spark> sparks;\n"))!;

        Assert.That(problem.Message, Does.Contain("static Spark born(inout Birth b)"));
    }

    /// <summary>Every doc shader's folder.</summary>
    private static string[] DocStacks() =>
        [.. Directory.GetDirectories(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ShippedLibrary.Path)!)!, "DocShaders"), "*", SearchOption.AllDirectories)
            .Where(folder => Directory.GetFiles(folder, "*.slang").Length > 0)
            .Order()];

    [TestCaseSource(nameof(DocStacks))]
    public void DocShadersCompile(string folder) =>
        Assert.That(ShippedEffectsTests.Compile(folder).Spirv.Length, Is.GreaterThan(20));
}
