using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>
/// More of completion's rule book (SlangCompletionsTests.Rules has the rest), on the shipped library: attributes,
/// the stack's resources, values of the type an argument wants, a chain's order after a shape's dot, and swizzles.
/// Each row: the code with the caret at its end, the names that must come first (in that order), and names that mustn't show.
/// </summary>
[TestFixture, Parallelizable(ParallelScope.Self)]
public sealed class SlangCompletionPlacesTests
{
    private const string Body = "float4 shade(Canvas canvas)\n{\n    ";

    /// <summary>A graph's declarations, as a stack's other file would have them.</summary>
    private const string Graph = "[Size(64)] List<uint> pool;\n[Size(8)] Image<float4> field;\nStored<uint> count;\n";

    private SlangCompletions _completions = null!;

    [OneTimeSetUp]
    public void Build()
    {
        ShaderConstants constants = ShaderConstants.FromSources(ShippedLibrary.Sources);
        _completions = SlangCompletions.FromSources(ShippedLibrary.Sources, constants, [("time", "float", "Seconds."), ("mouse", "float2", null)]);
    }

    /// <summary>What's offered at the code's <c>|</c>, else at its end.</summary>
    private List<Completion> At(string code)
    {
        if (!code.Contains('|'))
            code += "|";
        string[] lines = code.Replace("|", "").Split('\n');
        int line = code[..code.IndexOf('|')].Count(c => c == '\n');
        string before = code[..code.IndexOf('|')].Split('\n')[^1];
        return _completions.At(before, lines, out _, line) ?? [];
    }

    [TestCase("[Tar", new[] { "Target" }, new string[0],
        TestName = "Attribute: typed after [ finds the library's")]
    [TestCase(Graph + "[Pass(", new[] { "groups", "over", "count", "field", "pool" }, new[] { "Arc" },
        TestName = "Attribute arguments: its keys, then the stack's resources, never shapes")]
    [TestCase(Graph + "[Pass(over: ", new[] { "count", "field", "pool" }, new[] { "over" },
        TestName = "Attribute arguments: after a key, the resources; a key given isn't offered again")]
    [TestCase(Graph + Body + "po", new[] { "pool" }, new string[0],
        TestName = "Resources: a generic declaration is a word the code has")]
    [TestCase(Body + "float2 here = canvas.centred;\n    let c = Circle(10);\n    let d = c.moved(", new[] { "here", "mouse" }, new string[0],
        TestName = "Typed values: an argument's type finds the code's and the host's values of it first")]
    [TestCase(Body + "float2 here = ", new[] { "mouse" }, new[] { "here" },
        TestName = "Typed values: the value being declared isn't offered for itself")]
    [TestCase(Body + "float r = 4;\n    float d = ", new[] { "Arc" }, new string[0],
        TestName = "Typed values: after what makes the type, where a rule makes it")]
    [TestCase(Body + "let s = Circle(10);\n    let t = s.", new[] { "anchored", "elongated", "grown", "hollowed" }, new[] { "xanaduShapeSite" },
        TestName = "Shape chain: what changes it first, the library's hooks never")]
    [TestCase(Body + "let s = Circle(10);\n    let t = s.m", new[] { "mirrored", "moved", "melted", "meltedAnd", "meltedMinus", "minus", "measured", "move" }, new string[0],
        TestName = "Shape chain: changes, then joins, then the rest, within a match")]
    [TestCase(Body + "float2 p = canvas.centred;\n    let q = p.x", new[] { "x", "xy" }, new[] { "z", "xyz" },
        TestName = "Swizzles: sized to the vector")]
    [TestCase(Body + "float4 p = canvas.centred.xyxy;\n    let q = p.zx", new[] { "zx" }, new string[0],
        TestName = "Swizzles: any one the vector takes, once typed")]
    [TestCase(Body + "float3 p = 0;\n    let q = p.zxy.x", new[] { "x", "xy", "xyz" }, new[] { "xyzw" },
        TestName = "Swizzles: a chain walks on through a typed swizzle")]
    public void Rules(string code, string[] first, string[] absent)
    {
        List<string> names = At(code).ConvertAll(c => c.Name);
        Assert.That(names.Take(first.Length), Is.EqualTo(first), string.Join(", ", names.Take(first.Length + 6)));
        foreach (string name in absent)
            Assert.That(names, Does.Not.Contain(name));
    }

    [Test]
    public void AttributesForAFunctionComeFirstAboveOne()
    {
        List<Completion> offered = At("[|\nvoid blow(uint i) { }");
        int pass = offered.FindIndex(c => c.Name == "Pass"), size = offered.FindIndex(c => c.Name == "Size");
        Assert.That(pass, Is.GreaterThanOrEqualTo(0).And.LessThan(size));
        Assert.That(offered.Find(c => c.Name == "Pass").Text, Is.EqualTo("Pass($END$)"));

        List<Completion> resource = At("[|\nList<uint> pool;");
        Assert.That(resource.FindIndex(c => c.Name == "Size"), Is.LessThan(resource.FindIndex(c => c.Name == "Pass")));
        List<Completion> loop = At(Body + "[|\n    for (int i = 0; i < 4; i++) { }");
        Assert.That(loop[0].Name, Is.AnyOf("branch", "flatten", "loop", "unroll"));
    }

    [Test]
    public void ASwizzleSaysWhatItGives()
    {
        Completion rgb = At(Body + "colour c = colours.red;\n    let k = c.").Find(c => c.Name == "rgb");
        Assert.That(rgb.Detail, Is.EqualTo("float3"));
    }
}
