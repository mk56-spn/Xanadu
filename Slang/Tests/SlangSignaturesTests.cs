using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

[TestFixture]
public sealed class SlangSignaturesTests
{
    [Test]
    public void CallAtCountsCommasAtTheCallsOwnDepth()
    {
        string[] lines = ["float f() {", "    return clamp(max(a, b), (c, d) + 1, |);", "}"];
        int caret = lines[1].IndexOf('|');
        CallAtCaret? call = SlangSignatures.CallAt(lines, 1, caret);
        Assert.That(call, Is.Not.Null);
        Assert.That(call!.Value.Name, Is.EqualTo("clamp"));
        Assert.That((call.Value.NameLine, call.Value.NameColumn, call.Value.Argument, call.Value.Arguments), Is.EqualTo((1, 11, 2, 3)));
    }

    [Test]
    public void CallAtLooksThroughAGroupingBracketAndAcrossLines()
    {
        string[] lines = ["let s = Box(", "    float2(1.0),", "    (2.0 + x"];
        CallAtCaret? call = SlangSignatures.CallAt(lines, 2, lines[2].Length);
        Assert.That(call?.Name, Is.EqualTo("Box"));
        Assert.That(call!.Value.Argument, Is.EqualTo(1));
    }

    [Test]
    public void CallAtIsNothingOutsideACallOrPastAStatement()
    {
        Assert.That(SlangSignatures.CallAt(["float x = 1.0;"], 0, 9), Is.Null);
        Assert.That(SlangSignatures.CallAt(["if (a > 1) { b"], 0, 14), Is.Null);
        Assert.That(SlangSignatures.CallAt(["if (a > "], 0, 8), Is.Null, "if is no call");
        Assert.That(SlangSignatures.CallAt(["f(x); g"], 0, 7), Is.Null);
        Assert.That(SlangSignatures.CallAt(["// f(x"], 0, 6), Is.Null, "in a comment");
    }

    [Test]
    public void LinesMarkTheParametersAndWhichOverloadsStillFit()
    {
        Completion[] described =
        [
            new("mix", CompletionKind.Function, "(float a, float b) → float"),
            new("mix", CompletionKind.Function, "(float3 a, float3 b, float t) → float3"),
            new("mix", CompletionKind.Variable, "float"),
        ];
        var lines = SlangSignatures.Lines(described, new CallAtCaret("mix", 0, 0, 0, 3, 2, 3));
        Assert.That(lines.Select(l => (l.Label, l.Fits)), Is.EqualTo(new[]
        {
            ("mix(float a, float b) → float", false),
            ("mix(float3 a, float3 b, float t) → float3", true),
        }));
        Assert.That(Lit(lines[0]), Is.Null);
        Assert.That(Lit(lines[1]), Is.EqualTo("float t"));
    }

    [TestCase("Spawn(Prefab prefab, Part parts…)", "Spawn(a, b, c", "Part parts…", TestName = "The last parameter again, when it takes any number")]
    [TestCase("Shape(float3 half, float radius)", "Shape(radius: 5", "float radius", TestName = "The one an argument names")]
    [TestCase("Shape(float3 half, float radius)", "Shape(f(1, 2), ", "float radius", TestName = "Commas in an inner call aside")]
    [TestCase("Shape(float3 half, float radius)", "Shape(size: 5", null, TestName = "None for a name it doesn't have")]
    public void TheParameterTheCaretIsInIsLit(string signature, string code, string? lit)
    {
        int open = signature.IndexOf('(');
        CallAtCaret call = SlangSignatures.CallAt([code], 0, code.Length)!.Value;
        Assert.That(Lit(SlangSignatures.Lines([new Completion(signature[..open], CompletionKind.Function, signature[open..])], call)[0]), Is.EqualTo(lit));
    }

    private static string? Lit(SignatureLine line) => line.Lit is { } span ? line.Label[span.Start..span.End] : null;

    [Test]
    public void ParametersOfAnEmptyCallAreNone() =>
        Assert.That(SlangSignatures.Parameters("f() → float"), Is.Empty);

    [Test]
    public void DescribeGivesEveryOverloadOfTheCodesOwnFunction()
    {
        var completions = SlangCompletions.FromSources([], ShaderConstants.Library);
        string[] code = ["float twice(float x) { return x * 2.0; }", "float2 twice(float2 x) { return x * 2.0; }", "float y = twice(1.0);"];
        var found = completions.Describe(code[2], 11, code, out _);
        Assert.That(found?.Select(c => c.Detail), Is.EqualTo(new[] { "(float x) → float", "(float2 x) → float2" }));
    }
}
