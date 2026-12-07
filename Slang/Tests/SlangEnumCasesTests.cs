using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>XS012: an enum's cases sharing a line are warned about, and the fix writes one case a line.</summary>
[TestFixture]
public sealed class SlangEnumCasesTests
{
    private static readonly HashSet<string> Names = ["float", "uint"];

    private static List<SlangProblem> Found(string code) => [.. SlangLint.Check(code, Names).Where(found => found.Rule == SlangRule.EnumCasesPacked)];

    /// <summary>The fix put into the code.</summary>
    private static string Fixed(string code)
    {
        SlangProblem problem = Found(code).Single();
        string[] lines = code.Split('\n');
        SlangEdit edit = SlangFixes.For(problem, lines, Names).Single().Edits.Single();
        int from = lines.Take(edit.Line).Sum(line => line.Length + 1) + edit.From;
        int to = lines.Take(edit.EndLine).Sum(line => line.Length + 1) + edit.To;
        return code[..from] + edit.Text + code[to..];
    }

    [Test]
    public void CasesOnOneRowAreAWarning()
    {
        SlangProblem problem = Found("enum Look : uint\n{\n    Boxes, Captions, Buttons,\n};").Single();
        Assert.That(problem.Severity, Is.EqualTo(SlangSeverity.Warning));
        Assert.That(problem.Message, Does.StartWith("XS012 · enum Look"));
        Assert.That((problem.Line, problem.Column), Is.EqualTo((1, 1)));
    }

    [Test]
    public void ACaseOnABracesLineIsAWarning()
    {
        Assert.That(Found("enum A { One };"), Has.Count.EqualTo(1));
        Assert.That(Found("enum A\n{\n    One,\n    Two };"), Has.Count.EqualTo(1));
    }

    [Test]
    public void OneCaseALineIsFine() =>
        Assert.That(Found("enum Kind : uint\n{\n    Root,\n    Meter = 4,\n    Toggle\n};"), Is.Empty);

    [Test]
    public void TheFixWritesOneCaseALine() =>
        Assert.That(Fixed("    enum Kind : uint { Root, Meter = 4, Toggle = Meter + (1 << 2) };\nuint k;"), Is.EqualTo(
            "    enum Kind : uint\n    {\n        Root,\n        Meter = 4,\n        Toggle = Meter + (1 << 2),\n    };\nuint k;"));

    [Test]
    public void TheFixKeepsABodyOnItsOwnLines() =>
        Assert.That(Fixed("enum Look\n{\n    Boxes, Captions,\n    Buttons,\n};"), Is.EqualTo(
            "enum Look\n{\n    Boxes,\n    Captions,\n    Buttons,\n};"));

    [Test]
    public void ABodyWithCommentsIsWarnedButNotRewritten()
    {
        string code = "enum Look\n{\n    Boxes, Captions, // the plain ones\n};";
        SlangProblem problem = Found(code).Single();
        Assert.That(SlangFixes.For(problem, code.Split('\n'), Names), Is.Empty);
    }
}
