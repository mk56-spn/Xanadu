using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>XS010: an if that could leave early is suggested, and its fix written out a level less nested.</summary>
[TestFixture]
public sealed class SlangEarlyReturnTests
{
    private static readonly HashSet<string> Names = ["float", "float2", "float4", "int", "uint", "colour"];

    /// <summary>The early-return suggestion's fix put into the code.</summary>
    private static string Fixed(string code)
    {
        SlangProblem problem = SlangLint.Check(code, Names).Single(found => found.Rule == SlangRule.EarlyReturn);
        Assert.That(problem.Severity, Is.EqualTo(SlangSeverity.Suggestion));
        string text = string.Join('\n', code.Split('\n'));
        SlangEdit edit = SlangFixes.For(problem, code.Split('\n'), Names).Single().Edits.Single();
        string[] lines = text.Split('\n');
        int from = lines.Take(edit.Line).Sum(line => line.Length + 1) + edit.From;
        int to = lines.Take(edit.EndLine).Sum(line => line.Length + 1) + edit.To;
        return text[..from] + edit.Text + text[to..];
    }

    private static bool Suggested(string code) => SlangLint.Check(code, Names).Exists(found => found.Rule == SlangRule.EarlyReturn);

    [Test]
    public void ATrailingIfInAVoidFunctionReturnsEarly() =>
        Assert.That(Fixed("""
            void build(uint at)
            {
                uint n = at * 2;
                if (n < 10)
                {
                    write(n);
                    write(n + 1);
                }
            }
            """), Is.EqualTo("""
            void build(uint at)
            {
                uint n = at * 2;
                if (n >= 10)
                    return;
                write(n);
                write(n + 1);
            }
            """));

    [Test]
    public void ATrailingIfInALoopContinues() =>
        Assert.That(Fixed("""
            void build()
            {
                for (int i = 0; i < 4; i++)
                {
                    if (ready(i))
                    {
                        write(i);
                        // and the next
                        write(i + 1);
                    }
                }
            }
            """), Is.EqualTo("""
            void build()
            {
                for (int i = 0; i < 4; i++)
                {
                    if (!ready(i))
                        continue;
                    write(i);
                    // and the next
                    write(i + 1);
                }
            }
            """));

    [Test]
    public void AnIfReturningBeforeTheLastReturnIsTurnedRound() =>
        Assert.That(Fixed("""
            float4 shade(float d)
            {
                if (d > 0 && d < 1)
                {
                    float k = d * d;
                    return float4(k);
                }
                return float4(0);
            }
            """), Is.EqualTo("""
            float4 shade(float d)
            {
                if (!(d > 0 && d < 1))
                    return float4(0);
                float k = d * d;
                return float4(k);
            }
            """));

    [Test]
    public void AnElseAfterAReturnIsDropped() =>
        Assert.That(Fixed("""
            float4 shade(float d)
            {
                if (d < 0)
                {
                    return float4(1);
                }
                else
                {
                    float k = d * d;
                    return float4(k);
                }
            }
            """), Is.EqualTo("""
            float4 shade(float d)
            {
                if (d < 0)
                {
                    return float4(1);
                }
                float k = d * d;
                return float4(k);
            }
            """));

    [Test]
    public void ALoneLeavingElseGoesFirst() =>
        Assert.That(Fixed("""
            float4 shade(float d)
            {
                float4 c = float4(0);
                if (d < 1)
                {
                    c.r = d;
                    c.g = d * d;
                }
                else
                    return c;
                return c * 2;
            }
            """), Is.EqualTo("""
            float4 shade(float d)
            {
                float4 c = float4(0);
                if (d >= 1)
                    return c;
                c.r = d;
                c.g = d * d;
                return c * 2;
            }
            """));

    [TestCase("void f()\n{\n    if (a)\n    {\n        b();\n    }\n}", TestName = "OneStatementIsLeftNested")]
    [TestCase("void f()\n{\n    if (a)\n    {\n        b();\n        c();\n    }\n    d();\n}", TestName = "AnIfWithCodeAfterItIsLeft")]
    [TestCase("float f()\n{\n    if (a)\n    {\n        b();\n        c();\n    }\n}", TestName = "NotInAFunctionThatReturnsAValueWithoutAReturnAfter")]
    [TestCase("void f()\n{\n    for (int i = 0; i < 2; i++)\n        if (a)\n        {\n            b();\n            c();\n        }\n}", TestName = "TheBracelessBodyOfALoopIsLeft")]
    [TestCase("void f()\n{\n    if (a)\n    {\n        b();\n    }\n    else if (c)\n    {\n        return;\n    }\n}", TestName = "AnElseIfChainIsLeft")]
    [TestCase("void f()\n{\n    if (a) { b(); c(); }\n}", TestName = "ABlockOnOneLineIsLeft")]
    public void NothingToSuggest(string code) => Assert.That(Suggested(code), Is.False);
}
