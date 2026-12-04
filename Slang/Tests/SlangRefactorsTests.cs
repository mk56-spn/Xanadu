using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

[TestFixture]
public sealed class SlangRefactorsTests
{
    /// <summary>The edits put into the text, from the end back, as the editor does.</summary>
    internal static string Applied(string[] lines, IEnumerable<SlangEdit> edits)
    {
        var text = new List<string>(lines);
        foreach (SlangEdit edit in edits.OrderByDescending(e => e.Line).ThenByDescending(e => e.From))
        {
            int last = edit.EndLine >= 0 ? edit.EndLine : edit.Line;
            string joined = text[edit.Line][..edit.From] + edit.Text + text[last][edit.To..];
            text.RemoveRange(edit.Line, last - edit.Line + 1);
            text.InsertRange(edit.Line, joined.Split('\n'));
        }

        return string.Join('\n', text);
    }

    [Test]
    public void ExtractVariableLetsTheSelectionOnTheLineBefore()
    {
        string[] lines =
        [
            "float4 shade(float2 p)",
            "{",
            "    float d = length(p - 0.5) * 2.0;",
            "    return float4(d);",
            "}",
        ];
        SlangRefactor? done = SlangRefactors.ExtractVariable(lines, (2, 21), (2, 28));
        Assert.That(done, Is.Not.Null);
        Assert.That(Applied(lines, done!.Edits), Is.EqualTo(string.Join('\n',
            "float4 shade(float2 p)",
            "{",
            "    let value = p - 0.5;",
            "    float d = length(value) * 2.0;",
            "    return float4(d);",
            "}")));
        Assert.That(done.Caret, Is.EqualTo((3, 26)));
    }

    [Test]
    public void ExtractVariableNamesAMadeTypeAfterIt()
    {
        string[] lines = ["float f() {", "    return Box(float2(1.0), 2.0).at(0.0);", "}"];
        SlangRefactor? done = SlangRefactors.ExtractVariable(lines, (1, 11), (1, 32));
        Assert.That(Applied(lines, done!.Edits), Does.Contain("let box = Box(float2(1.0), 2.0);").And.Contain("return box.at(0.0);"));
    }

    [Test]
    public void ExtractVariableRefusesHalfAnExpressionOrAStatement()
    {
        string[] lines = ["float f(float a) {", "    float b = a * 2.0 + 1.0;", "    return b;", "}"];
        Assert.That(SlangRefactors.ExtractVariable(lines, (1, 14), (1, 20)), Is.Null, "a * ");
        Assert.That(SlangRefactors.ExtractVariable(lines, (1, 4), (1, 28)), Is.Null, "the whole statement");
        Assert.That(SlangRefactors.ExtractVariable(["uniform float x = 1.0;"], (0, 18), (0, 21)), Is.Null, "outside a function");
    }

    [Test]
    public void InlineVariablePutsItsValueInEachUseBracketedWhereNeeded()
    {
        string[] lines =
        [
            "float f(float a)",
            "{",
            "    let k = a + 1.0;",
            "    float b = k * 2.0;",
            "    return max(k, b);",
            "}",
        ];
        SlangRefactor? done = SlangRefactors.InlineVariable(lines, 2, 8);
        Assert.That(done, Is.Not.Null);
        Assert.That(Applied(lines, done!.Edits), Is.EqualTo(string.Join('\n',
            "float f(float a)",
            "{",
            "    float b = (a + 1.0) * 2.0;",
            "    return max(a + 1.0, b);",
            "}")));
        Assert.That(done.Caret, Is.EqualTo((2, 14)));
    }

    [Test]
    public void InlineVariableWorksFromAUseAndLeavesSimpleValuesBare()
    {
        string[] lines = ["float f(float2 p) {", "    float r = length(p);", "    return r * r;", "}"];
        SlangRefactor? done = SlangRefactors.InlineVariable(lines, 2, 11);
        Assert.That(Applied(lines, done!.Edits), Is.EqualTo("float f(float2 p) {\n    return length(p) * length(p);\n}"));
    }

    [Test]
    public void InlineVariableRefusesOneWrittenAgainOrAParameter()
    {
        string[] lines = ["float f(float a) {", "    float b = a;", "    b += 1.0;", "    return b;", "}"];
        Assert.That(SlangRefactors.InlineVariable(lines, 1, 10), Is.Null, "written after");
        Assert.That(SlangRefactors.InlineVariable(lines, 0, 14), Is.Null, "a parameter");
        string[] parts = ["float f() {", "    float3 c = 0;", "    c.x = 1.0;", "    return c.x;", "}"];
        Assert.That(SlangRefactors.InlineVariable(parts, 1, 11), Is.Null, "a part written");
    }

    [Test]
    public void ExtractFunctionTakesFreeLocalsAndReturnsTheOneReadAfter()
    {
        string[] lines =
        [
            "/// Shades.",
            "float4 shade(float2 uv)",
            "{",
            "    float k = 2.0;",
            "    float3 c = float3(uv, 0.0);",
            "    c = c * k;",
            "    float3 d = c + 1.0;",
            "    return float4(d, 1.0);",
            "}",
        ];
        (SlangRefactor? done, string? refused) = SlangExtractFunction.For(lines, (5, 0), (6, 23));
        Assert.That(refused, Is.Null);
        Assert.That(Applied(lines, done!.Edits), Is.EqualTo(string.Join('\n',
            "float3 extracted(float3 c, float k)",
            "{",
            "    c = c * k;",
            "    float3 d = c + 1.0;",
            "    return d;",
            "}",
            "",
            "/// Shades.",
            "float4 shade(float2 uv)",
            "{",
            "    float k = 2.0;",
            "    float3 c = float3(uv, 0.0);",
            "    float3 d = extracted(c, k);",
            "    return float4(d, 1.0);",
            "}")));
        Assert.That(done.Caret, Is.EqualTo((12, 24)));
    }

    [Test]
    public void ExtractFunctionHandsBackAWrittenLocal()
    {
        string[] lines = ["float f(float a) {", "    var t = 0.0;", "    t = a * 3.0;", "    return t;", "}"];
        (SlangRefactor? done, _) = SlangExtractFunction.For(lines, (2, 0), (2, 16));
        string applied = Applied(lines, done!.Edits);
        Assert.That(applied, Does.StartWith("float extracted(float t, float a)\n{\n    t = a * 3.0;\n    return t;\n}"));
        Assert.That(applied, Does.Contain("    t = extracted(t, a);"));
    }

    [Test]
    public void ExtractFunctionRefusesWithAReason()
    {
        string[] lines =
        [
            "float f(float a) {",
            "    let b = a * 2.0;",
            "    float x = b;",
            "    float y = b;",
            "    if (a > 0.0) return x;",
            "    return x + y + b;",
            "}",
        ];
        Assert.That(SlangExtractFunction.For(lines, (2, 0), (3, 16)).Refused, Does.StartWith("More than one value"));
        Assert.That(SlangExtractFunction.For(lines, (4, 0), (4, 26)).Refused, Does.Contain("return"));
        Assert.That(SlangExtractFunction.For(lines, (2, 4), (2, 10)).Refused, Does.StartWith("Select whole statements"));
        Assert.That(SlangExtractFunction.For(["float f(float a) {", "    let b = a * 2.0;", "    float x = b;", "    return x;", "}"], (2, 0), (2, 16)).Refused,
            Does.Contain("type of b"));
    }

    [Test]
    public void ExtractedFunctionCompiles()
    {
        ShippedLibrary.UseForCompiling();
        string[] lines =
        [
            "float4 shade(ItemInput i)",
            "{",
            "    float k = 2.0;",
            "    float3 c = i.colour.rgb;",
            "    c = c * k;",
            "    c.x += k;",
            "    return float4(c, 1.0);",
            "}",
        ];
        (SlangRefactor? done, string? refused) = SlangExtractFunction.For(lines, (4, 0), (5, 13));
        Assert.That(refused, Is.Null);
        string source = Applied(lines, done!.Edits);
        Assert.DoesNotThrow(() => SlangShaders.CompileEffectBody("extracted", source), source);
    }
}
