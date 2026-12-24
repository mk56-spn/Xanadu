using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>The Spine compiler's plan, on snippets written here.</summary>
[TestFixture]
public sealed class SpineCompilerTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void ComponentStridesComeFromReflectionInScalarLayout()
    {
        const string src = """
            component Moving { float3 at; float speed; }
            component Packed { float3 a; float3 b; uint c; }
            tag Fast;
            void Frame() { Move(); }
            void Move(ref Moving m) { m.at.x += m.speed * dt; }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("move.xs", src)]);

        Assert.That(plan.Components.Single(c => c.Name == "Moving").Stride, Is.EqualTo(16));
        Assert.That(plan.Components.Single(c => c.Name == "Packed").Stride, Is.EqualTo(28));
        // Components first, then tags; what drawing and links read is in every plan.
        Assert.That(plan.KindCount, Is.EqualTo(plan.Components.Count + plan.Tags.Count));
        Assert.That(plan.Tags.Single(t => t.Name == "Fast").Kind, Is.EqualTo(plan.KindCount - 1));
    }

    [Test]
    public void ARowIsNotMeasuredByAnotherWhoseNameStartsTheSame()
    {
        const string src = """
            component Maps { uint n; }
            component Map_x { uint2 n; }
            component Map { float4 colours[8]; }
            void Frame() { Fill(); }
            void Fill(ref Map m, ref Maps s, ref Map_x x) { m.colours[7].x += 1; s.n++; x.n.x++; }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("maps.xs", src)]);

        Assert.That(new[] { "Map", "Maps", "Map_x" }.Select(name => plan.Components.Single(c => c.Name == name).Stride), Is.EqualTo(new[] { 128, 4, 8 }));
    }

    [Test]
    public void ScalarsSitAtTheirReflectedOffsets()
    {
        const string src = """
            [Default(3)] uniform uint rounds;
            uniform float2 pointer;
            uniform float4 tint;
            component Dot { float2 at; }
            void Frame() { Nudge(); }
            void Nudge(ref Dot d) { d.at += pointer * float(rounds) * tint.a; }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("nudge.xs", src)]);

        Assert.That(plan.Scalars.Select(s => (s.Name, s.Offset, s.Size)),
            Is.EqualTo(new[] { ("rounds", 0, 4), ("pointer", 16, 8), ("tint", 32, 16) }));
        Assert.That(plan.ScalarBytes, Is.EqualTo(48));
        // What [Default] says comes with the slot, so a tool's slider starts where the world does.
        Assert.That(plan.Scalars.Select(s => s.Default.X), Is.EqualTo(new[] { 3f, 0f, 0f }));
    }

    [Test]
    public void GpuCountsAndConditionsDispatchIndirectAndLiteralsDirect()
    {
        const string src = """
            inbox float4 rows;
            outbox uint seen[1];
            uniform uint levels;

            void Frame()
            {
                Literal();
                Counted();
                if (levels > 2) Gated();
                for (uint r = 0; r < 6; r++) Rounds(r);
            }
            [Threads(256)] void Literal(uint i) { seen[0] = i; }
            [Threads(rows.count)] void Counted(uint i) { seen[0] = i; }
            void Gated() { seen[0] = 7; }
            [Groups(2, 64)] void Rounds(uint group, uint thread, uint r) { seen[0] = r; }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("counts.xs", src)]);
        Doll1Step Step(string name) => plan.OwnSteps().Single(s => s.Name == name);

        Assert.That(Step("Literal__0").Args, Is.Null);
        Assert.That(Step("Literal__0").DirectX, Is.EqualTo(4u));
        // An inbox's count holds through a frame: its args are batched, worked out with the world's changes.
        Assert.That((Step("Counted__0").Args, Step("Counted__0").Batched), Is.EqualTo(((CompiledShader?)null, true)));
        Assert.That(Step("Gated__0").Args is not null || Step("Gated__0").Batched);
        Assert.That((Step("Rounds__0").Args, Step("Rounds__0").DirectX), Is.EqualTo(((CompiledShader?)null, 2u)));
        Assert.That(plan.OwnSteps().Select(s => s.Name).Where(n => !n.StartsWith("_spine")), Is.EqualTo(new[] { "Literal__0", "Counted__0", "Gated__0" }.Concat(Enumerable.Range(0, 6).Select(r => $"Rounds__{r}"))));
    }

    [Test]
    public void ALookReadsAnInboxCount()
    {
        const string src = """
            component Bars { float4 colour; }
            inbox float4 samples;
            void Frame() { }
            colour BarsLook(in Bars b, Pixel px) { return b.colour * float(samples.count); }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("bars.xs", src)]);

        Assert.That(plan.Shaders.Fragments.Single().Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void PureLibraryImportsResolve()
    {
        const string src = """
            import xanadu.math;
            import xanadu.colour;
            component Swatch { float4 colour; }
            void Frame() { Tint(); }
            void Tint(ref Swatch s) { s.colour.rgb = saturate(s.colour.rgb); }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("swatch.xs", src)]);

        Assert.That(plan.OwnSteps().Single().Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void ACornerSystemDrawsAnEntitysDynamicMeshAnInstanceAPrimitive()
    {
        const string src = """
            struct Bar { float4 box; float4 colour; };
            component Bars { uint count; float4 colour; }
            component Look { float soft; }

            void Frame() { Fill(); }
            void Fill(Entity e, in Bars bars)
            {
                FrameSlice<Bar> rows = frameArena.alloc<Bar>(bars.count);
                for (uint i = 0; i < bars.count; i++)
                {
                    Bar b = { float4(i * 40.0, 0.0, 30.0, 200.0), bars.colour };
                    rows[i] = b;
                }
                cmd.Add(e, DynamicMesh(rows));
            }

            [Corners(6)] void BarCorners(Corner c, Bar b, Entity e, in Look look)
            {
                static const float2 at[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
                float2 k = at[c.index];
                c.place(b.box.xy + k * b.box.zw, k, k * b.box.zw, b.box.zw);
            }

            colour BarLook(in Look look, in DynamicMesh mesh, Pixel px)
            {
                Bar b = mesh.at<Bar>(px.primId);
                return b.colour * saturate(look.soft);
            }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("bars.xs", src)]);

        Assert.That(plan.Components.Select(c => c.Name), Does.Contain("DynamicMesh").And.Contain("DrawRect"));
        Assert.That(plan.Components.Single(c => c.Name == "DynamicMesh").Stride, Is.EqualTo(16));
        Assert.That(plan.Shaders.Corners.Select(c => (c.Source, c.Name)), Is.EqualTo(new[] { (1, "BarCorners") }));
        Assert.That(plan.Shaders.Corners[0].Shader.Spirv.Length, Is.GreaterThan(20));
        Assert.That(plan.Runtime.Sort.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void BindlessTextureAndArraySamplingCompiles()
    {
        const string src = """
            component Sprite { uint texIdx; uint atlasIdx; uint page; }

            void Frame() { }
            colour SpriteLook(in Sprite s, Pixel px)
            {
                float4 a = sampleTexture(s.texIdx, px.uv);
                float4 b = sampleTextureArray(s.atlasIdx, px.uv, s.page);
                return a * b;
            }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("sprite.xs", src)]);
        Assert.That(plan.Shaders.Fragments, Has.Count.EqualTo(1));
        Assert.That(plan.Shaders.Fragments[0].Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void CostAndValueMapsCompileWithRangeOutbox()
    {
        const string src = """
            component Tint { float4 colour; }

            void Frame() { }
            colour TintLook(in Tint t, Pixel px)
            {
                float d = length(px.uv - float2(0.5, 0.5));
                return t.colour * (1.0 - d);
            }
            """;

        SpinePlan cost = SpineBackend.CompileFrames([("tint.xs", src)], SpineInstrumentation.Cost());
        Assert.That(cost.Outboxes.Select(o => o.Name), Does.Contain(FrameRanges.List));
        Assert.That(cost.Doll1Steps.Select(s => s.Name), Does.Contain("xanaduRangesRoll"));
        Assert.That(cost.Shaders.Fragments[0].Shader.Spirv.Length, Is.GreaterThan(20));

        SpinePlan val = SpineBackend.CompileFrames([("tint.xs", ValueMap.Held(src, 6, SpineInstrumentation.Set, out string? shown))], SpineInstrumentation.Value());
        Assert.That(shown, Is.EqualTo("d"));
        Assert.That(val.Outboxes.Select(o => o.Name), Does.Contain(FrameRanges.List));
        Assert.That(val.Doll1Steps.Select(s => s.Name), Does.Contain("xanaduRangesRoll"));
        Assert.That(val.Shaders.Fragments[0].Shader.Spirv.Length, Is.GreaterThan(20));
    }
}
