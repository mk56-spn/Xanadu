using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Which stored vector constants become getters (<see cref="SlangModules.AsGetters(string)"/>), and that the ones left as written compile.</summary>
[TestFixture]
[Parallelizable(ParallelScope.Self)]
public sealed class VectorConstantTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private static SpinePlan Compile(string game, string? other = null) =>
        SpineBackend.CompileFrames([("game.xs", game), .. other is null ? [] : new[] { ("other.xs", other) }]);

    [Test]
    public void VectorArraysStayArraysInAMethodAndAcrossModules()
    {
        SpinePlan plan = Compile("""
            module game;
            using pads as pads;
            const float3 Here[2] = { float3(1, 2, 3), float3(4, 5, 6) };
            struct S { float2 a(uint i) { static const float2 c[2] = { float2(1, 2), float2(3, 4) }; return c[i]; } };
            outbox float3 report[4];
            void Frame() { Fill(); }
            void Fill() { S s = {}; report[0] = float3(s.a(1), 0); report[1] = Here[1]; report[2] = pads.Pads[1]; report[3] = pads.Lone; }
            """, """
            module pads;
            public const float3 Pads[2] = { float3(1, 0, 0), float3(0, 1, 0) };
            public const float3 Lone = float3(0, 0, 1);
            """);

        Assert.That(plan.Doll1Steps, Is.Not.Empty);
    }

    [Test]
    public void AVectorConstantInAMethodStaysALocal()
    {
        SpinePlan plan = Compile("""
            module game;
            struct S { float2 a() { static const float2 c = float2(1, 2); return c; } };
            outbox float2 report[1];
            void Frame() { Fill(); }
            void Fill() { S s = {}; report[0] = s.a(); }
            """);

        Assert.That(plan.Doll1Steps, Is.Not.Empty);
    }

    [Test]
    public void LocalAndStructVectorConstantsWorkAcrossModules()
    {
        SpinePlan plan = Compile("""
            module game;
            using pads as pads;
            outbox float2 report[3];
            void Frame() { Fill(); }
            void Fill() { pads.Pad p = {}; report[0] = pads.corner(1); report[1] = pads.Pad.Middle; report[2] = p.twice; }
            """, """
            module pads;
            // A brace in a comment { and one in a string don't count.
            public float2 corner(uint i)
            {
                static const float2 near = float2(1, 2);
                if (i > 0u) { static const float2 far = float2(3, 4); return far; }
                return near;
            }
            public struct Pad
            {
                public static const float2 Middle = float2(0.5, 0.5);
                public property float2 twice { get { static const float2 two = float2(2, 2); return two * Middle; } }
            };
            """);

        Assert.That(plan.Doll1Steps, Is.Not.Empty);
    }

    [Test]
    public void OnlyModuleConstantsBecomeGetters()
    {
        const string constant = "static const float2 c = float2(1, 2);", getter = "property float2 c { get { return float2(1, 2); } }";
        foreach (string around in new[] { "$", "namespace n { $ }", "// {\n$", "/* void f() { */ $", "void f() { print(\"{\"); } $" })
            Assert.That(SlangModules.AsGetters(around.Replace("$", constant), requirePublic: false), Is.EqualTo(around.Replace("$", getter)));
        foreach (string around in new[] { "struct S : I { void f() { } $ }", "extension S { $ }", "namespace n { struct S { $ } }", "void f() { $ }", "struct S { void f() { $ } }", "void f() { if (a) { } $ }", "void f() { for (int i = 0; i < 2; i++) { $ } }",
            "property float2 p { get { $ return c; } }", "void f(struct S s) { // }\n$ }", "void f() { print(\"}\"); $ }" })
            Assert.That(SlangModules.AsGetters(around.Replace("$", constant), requirePublic: false), Is.EqualTo(around.Replace("$", constant)));
    }
}
