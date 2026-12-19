using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Compiling effect bodies: the wrapper, reflection of their values, kept
/// state, and errors landing on the author's own lines. Real Slang, real
/// library; no GPU.
/// </summary>
[TestFixture]
public sealed class SlangShadersTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    [Test]
    public void ABodyCompilesToSpirv()
    {
        CompiledShader compiled = SlangShaders.CompileEffectBody("test", """
            import xanadu;
            float4 shade(Canvas canvas) { return colours.gold * Circle(40).filled(); }
            """);

        Assert.That(compiled.Spirv.Length, Is.GreaterThan(20));
        // SPIR-V's magic number, little-endian.
        Assert.That(BitConverter.ToUInt32(compiled.Spirv, 0), Is.EqualTo(0x07230203u));
    }

    [Test]
    public void ABodyWithoutDeformKeepsTheStandardVertexStage() =>
        Assert.That(SlangShaders.CompileEffectBody("test", "float4 shade(ItemInput i) { return i.colour; }").Vertex, Is.Null);

    [Test]
    public void ADeformThatSamplesATextureReportsOnlyShadeCan()
    {
        var error = Assert.Throws<InvalidOperationException>(() => SlangShaders.CompileEffectBody("test", """
            import xanadu;
            ItemVertex deform(ItemVertex v) { v.position.y += screenTexture.SampleLevel(v.uv, 0).r; return v; }
            float4 shade(ItemInput i) { return i.colour; }
            """));

        Assert.That(error!.Message, Does.Contain("deform can't read textures"));
    }

    [Test]
    public void ADeformingEffectDrawsShapesBentOrAtRest() =>
        Assert.That(SlangShaders.CompileEffectBody("test", """
            import xanadu;
            ItemVertex deform(ItemVertex v) { v.position += random(v.local) * 22 * sin(time); return v; }
            float4 shade(ItemInput i, Canvas canvas)
            {
                let bent = Circle(100).measured();
                let straight = Circle(100).measured(i.rest.centred);
                return colours.white.painted(bent.outlined(2), colours.red).painted(straight.outlined(2) * i.rest.aspect, colours.gold);
            }
            """).Vertex, Is.Not.Null);

    [Test]
    public void ABoolUniformIsASwitch()
    {
        CompiledShader compiled = SlangShaders.CompileEffectBody("test",
            "import xanadu;\n[Default(1)] uniform bool glow;\nuniform bool other;\nfloat4 shade(Canvas canvas) { return glow && !other ? 1 : 0; }");

        ShaderParam glow = compiled.Params.Single(p => p.Name == "glow");
        Assert.That(glow.IsBool, Is.True);
        Assert.That(glow.Default.X, Is.EqualTo(1));
        Assert.That(compiled.Params.Single(p => p.Name == "other").Default.X, Is.EqualTo(0));
    }

    [TestCase("float4 shade() { return 1; }")]
    [TestCase("float4 shade(Canvas c) { return c.size.x; }")]
    [TestCase("float4 shade(ItemInput i) { return i.colour; }")]
    [TestCase("float4 shade(Canvas c, ItemInput i) { return i.colour * c.aspect; }")]
    [TestCase("float4 shade(ItemInput i, Canvas c) { return i.colour * c.aspect; }")]
    public void EveryShadeSignatureCompiles(string body)
    {
        Assert.DoesNotThrow(() => SlangShaders.CompileEffectBody("test", "import xanadu;\n" + body));
    }

    [Test]
    public void MatricesAndVectorsAreReflectedWithTheirShape()
    {
        CompiledShader compiled = SlangShaders.CompileEffectBody("test", """
            import xanadu;
            uniform float2x3 wide;
            uniform float3x3 turn;
            uniform uint2 cells;
            uniform bool3 masks;
            float4 shade() { return float4(wide[1].z + turn[2].x + cells.y + (masks.z ? 1 : 0)); }
            """);

        ShaderParam wide = compiled.Params.Single(p => p.Name == "wide");
        ShaderParam turn = compiled.Params.Single(p => p.Name == "turn");
        ShaderParam cells = compiled.Params.Single(p => p.Name == "cells");
        ShaderParam masks = compiled.Params.Single(p => p.Name == "masks");
        Assert.That((wide.Rows, wide.Columns, wide.IsMatrix), Is.EqualTo((2, 3, true)));
        // Row by row, 16 bytes apart: two rows of a float2x3 take 32 bytes.
        Assert.That(wide.Size, Is.EqualTo(32));
        Assert.That((turn.Rows, turn.Columns), Is.EqualTo((3, 3)));
        Assert.That((cells.Columns, cells.IsInt, cells.IsUnsigned, cells.IsMatrix), Is.EqualTo((2, true, true, false)));
        Assert.That((masks.Columns, masks.IsBool), Is.EqualTo((3, true)));
    }

    [Test]
    public void UniformsAreReflectedWithTheirDefaults()
    {
        CompiledShader compiled = SlangShaders.CompileEffectBody("test", """
            import xanadu;
            [Default(0.5)] uniform float strength;
            [Default(colours.gold)] uniform colour tint;
            uniform int steps;
            float4 shade() { return tint * strength * steps; }
            """);

        ShaderParam strength = compiled.Params.Single(p => p.Name == "strength");
        ShaderParam tint = compiled.Params.Single(p => p.Name == "tint");
        ShaderParam steps = compiled.Params.Single(p => p.Name == "steps");
        Assert.That(strength.Default.X, Is.EqualTo(0.5f));
        Assert.That(strength.Size, Is.EqualTo(4));
        Assert.That(tint.Size, Is.EqualTo(16));
        // A library constant in a [Default] becomes its numbers: gold is (1, 0.843, 0, 1).
        Assert.That(tint.Default.X, Is.EqualTo(1f).Within(0.01f));
        Assert.That(tint.Default.Y, Is.EqualTo(0.843f).Within(0.01f));
        Assert.That(steps.IsInt, Is.True);
        Assert.That(compiled.ParamsSize % 16, Is.Zero);
    }

    [Test]
    public void AnErrorPointsAtTheAuthorsLine()
    {
        Exception error = Assert.Catch(() => SlangShaders.CompileEffectBody("mine", """
            import xanadu;

            float4 shade()
            {
                return nothingByThisName;
            }
            """), "a body that doesn't compile throws with Slang's message")!;

        // Slang may throw its own exception type; what matters is the message names our line.
        Assert.That(SlangProblems.Parse(error.Message, "mine").Select(p => p.Line), Does.Contain(5));
    }

    [Test]
    public void OnlyABodyThatSamplesTheScreenReadsIt()
    {
        CompiledShader plain = SlangShaders.CompileEffectBody("test", "import xanadu;\nfloat4 shade(ItemInput i) { return i.colour; }");
        CompiledShader reading = SlangShaders.CompileEffectBody("test", "import xanadu;\nfloat4 shade(ItemInput i) { return sampleScreen(i.screenUv); }");

        Assert.That(plain.ReadsScreen, Is.False);
        Assert.That(reading.ReadsScreen, Is.True);
    }

    [Test]
    public void ChainedCallsAreRewrittenBeforeSlangSeesThem()
    {
        // Slang can't chain in-place calls; the host rewrites them to the -ed twins.
        Assert.DoesNotThrow(() => SlangShaders.CompileEffectBody("test", """
            import xanadu;
            float4 shade()
            {
                Circle c = Circle(40);
                c.move(float2(10, 0)).rotate(1);
                return c.filled();
            }
            """));
    }

    [Test]
    public void AToolCanDriveTheClock()
    {
        const string body = """
            import xanadu;
            uniform float2 xanaduClock;
            float4 shade(Canvas canvas) { return colours.gold * clock.looped(1).clip(0, 1).progress; }
            """;
        Assert.That(SlangShaders.DrivesClock(body), Is.True);
        Assert.That(SlangShaders.Wrap("test", body), Does.Contain("time = effect0::xanaduClock.x"));
        Assert.DoesNotThrow(() => SlangShaders.CompileEffectBody("test", body));
    }
}
