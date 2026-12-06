using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

[TestFixture]
public sealed class SlangCallHierarchyTests
{
    private static readonly string[] Brick =
    [
        "float wave(float x) { return sin(x); }",
        "float twice(float x)",
        "{",
        "    return wave(x) + wave(x * 2.0);",
        "}",
        "[Pass(64)]",
        "void update() { let w = twice(1.0); }",
    ];

    private static readonly string[] Shade =
    [
        "struct Ring",
        "{",
        "    float at(float x) { return wave(x); }",
        "}",
        "namespace rings { float many(float x) { return twice(x); } }",
        "float4 shade(ItemInput i) { return float4(wave(0.0)); } // wave( in a comment",
    ];

    [Test]
    public void CallersAreEachCallingFunctionOnceWithItsCalls()
    {
        var hierarchy = new SlangCallHierarchy([Brick, Shade]);
        var callers = hierarchy.Callers("wave");
        Assert.That(callers.Select(c => (c.Name, c.File, c.Line, c.Column)), Is.EqualTo(new[]
        {
            ("twice", 0, 1, 6),
            ("at", 1, 2, 10),
            ("shade", 1, 5, 7),
        }));
        Assert.That(callers[0].Calls, Is.EqualTo(new[] { new CallSite(0, 3, 11), new CallSite(0, 3, 21) }));
    }

    [Test]
    public void CallersOpenALevelFurtherAndSeeAttributedAndNamespacedFunctions()
    {
        var hierarchy = new SlangCallHierarchy([Brick, Shade]);
        Assert.That(hierarchy.Callers("twice").Select(c => c.Name), Is.EqualTo(new[] { "update", "many" }));
        Assert.That(hierarchy.Callers("update"), Is.Empty);
    }

    [Test]
    public void FunctionAtIsTheCalledNameOrTheFunctionRoundTheCaret()
    {
        var hierarchy = new SlangCallHierarchy([Brick]);
        Assert.That(hierarchy.FunctionAt(0, 3, 13), Is.EqualTo("wave"));
        Assert.That(hierarchy.FunctionAt(0, 0, 8), Is.EqualTo("wave"), "its declaration");
        Assert.That(hierarchy.FunctionAt(0, 3, 30), Is.EqualTo("twice"), "inside its body");
        Assert.That(hierarchy.FunctionAt(0, 5, 2), Is.Null, "an attribute, outside any body");
    }

    [Test]
    public void AGenericFunctionAndASystemCallToo()
    {
        string[] stack =
        [
            "void paint<M : IShape>(M shape) { wave(shape.size); }",
            "image float4 shown;",
            "system lit each pixel px in shown { shown[px] = wave(1.0); }",
        ];
        var hierarchy = new SlangCallHierarchy([stack]);
        Assert.That(hierarchy.Callers("wave").Select(c => (c.Name, c.Line, c.Column)), Is.EqualTo(new[] { ("paint", 0, 5), ("lit", 2, 7) }));
    }
}
