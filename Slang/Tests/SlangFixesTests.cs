using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Each problem with a quick fix, from the real lint or Slang, put in and checked.</summary>
[TestFixture]
public sealed class SlangFixesTests
{
    private static readonly HashSet<string> Names = ["colour", "colours", "Circle", "float", "int"];

    /// <summary>The first problem's first fix put into the code.</summary>
    private static string Fixed(string code, SlangProblem problem)
    {
        List<string> lines = [.. code.Split('\n')];
        SlangFix fix = SlangFixes.For(problem, lines, Names)[0];
        foreach (SlangEdit edit in fix.Edits.OrderByDescending(e => e.Line).ThenByDescending(e => e.From))
            lines[edit.Line] = lines[edit.Line][..edit.From] + edit.Text + lines[edit.Line][edit.To..];
        return string.Join('\n', lines);
    }

    [TestCase("float f()\n{\n    float a = 1 / 2;\n    return a;\n}", "1 / 2", "1.0 / 2")]
    [TestCase("float f(int n)\n{\n    float a = n / 3;\n    return a;\n}", "n / 3", "float(n) / 3")]
    [TestCase("float f()\n{\n    colour c;\n    return c.a;\n}", "colour c;", "colour c = colours.transparent;")]
    [TestCase("void f()\n{\n    s.anchored(mouse);\n}", "anchored(mouse)", "moved(mouse)")]
    [TestCase("float f(float2 d)\n{\n    float length = 2;\n    return length(d);\n}", "float length = 2;", "float lengthValue = 2;")]
    [TestCase("[Grid(8, 8)] ItemVertex deform(ItemVertex v) => v;\nsystem tick once {}", "[Grid(8, 8)] ", "")]
    [TestCase("ItemVertex deform(ItemVertex v) { v.wave(1, 2, 3); return v; }", "ItemVertex deform", "[Grid(96, 54)] ItemVertex deform")]
    public void ALintWarningsFix(string code, string was, string now)
    {
        SlangProblem problem = SlangLint.Check(code, Names).First(found => found.Rule != SlangRule.None);
        Assert.That(Fixed(code, problem), Is.EqualTo(code.Replace(was, now)));
    }

    [TestCase("    colour c = colurs.gold;\n    return c;", "colurs", "colours")]
    [TestCase("    colour c = colours.gold\n    return c;", "gold", "gold;")]
    public void SlangsOwnErrorsFix(string body, string was, string now)
    {
        ShippedLibrary.UseForCompiling();
        string code = $"import xanadu;\nfloat4 shade(Canvas canvas)\n{{\n{body}\n}}";
        System.Exception refused = Assert.Catch(() => SlangShaders.CompileEffectBody("fixes", code))!;
        SlangProblem problem = SlangProblems.Parse(refused.Message, "fixes", code.Split('\n')).First(found => found.Rule != SlangRule.None);
        Assert.That(Fixed(code, problem), Is.EqualTo(code.Replace(was, now)));
    }

    [TestCase("    Circle ring = Circle(100).hollowed(10);\n    c.paint(ring, colours.red);\n    c.paint(dot.and(ring), colours.green);\n    return c;",
        "Circle ring = Circle(100).hollowed(10);", "let ring = Circle(100).hollowed(10).measured();")]
    [TestCase("    let ring = Circle(100);\n    float a = ring.filled();\n    float b = ring.stroked(2);\n    return c * a * b;",
        "let ring = Circle(100);", "let ring = Circle(100).measured();")]
    public void AShapeWorkedOutTwiceIsMeasuredWhereItsMade(string body, string was, string now)
    {
        string code = $"float4 shade(Canvas canvas)\n{{\n    colour c = colours.transparent;\n    Circle dot = Circle(30);\n{body}\n}}";
        SlangProblem problem = Check(code).First(found => found.Rule == SlangRule.MeasureOnce);
        Assert.That(Fixed(code, problem), Is.EqualTo(code.Replace(was, now)));
    }

    [Test]
    public void AShapeAlsoDrawnElsewhereKeepsItsWarningWithoutAFix()
    {
        string code = "float4 shade(Canvas canvas)\n{\n    let ring = Circle(100);\n    float a = ring.filled();\n    float b = ring.filled();\n    float s = ring.moved(float2(4, 4)).filled();\n    return float4(a, b, s, 1);\n}";
        SlangProblem problem = Check(code).First(found => found.Rule == SlangRule.MeasureOnce);
        Assert.That(SlangFixes.For(problem, code.Split('\n'), Names), Is.Empty);
    }

    private static List<SlangProblem> Check(string code) =>
        SlangLint.Check(code, Names, SlangHints.FromLibrary(System.IO.Path.Combine(ShippedLibrary.Path, "xanadu")).Costs);

    [Test]
    public void ALineThatChangedSinceOffersNothing() =>
        Assert.That(SlangFixes.For(new SlangProblem(1, 1, "", SlangSeverity.Warning, SlangRule.WholeDivision), ["float a = 0.5;"], Names), Is.Empty);
}
