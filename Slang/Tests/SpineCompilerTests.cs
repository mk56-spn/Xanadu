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
            system move each entity e (inout Moving m) { m.at.x += m.speed * dt; }
            """;

        SpinePlan plan = SpineBackend.Compile([("move.xs", src)]);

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
            system fill each entity e (inout Map m, inout Maps s, inout Map_x x) { m.colours[7].x += 1; s.n++; x.n.x++; }
            """;

        SpinePlan plan = SpineBackend.Compile([("maps.xs", src)]);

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
            system nudge each entity e (inout Dot d) { d.at += pointer * float(rounds) * tint.a; }
            """;

        SpinePlan plan = SpineBackend.Compile([("nudge.xs", src)]);

        Assert.That(plan.Scalars.Select(s => (s.Name, s.Offset, s.Size)),
            Is.EqualTo(new[] { ("rounds", 0, 4), ("pointer", 16, 8), ("tint", 32, 16) }));
        Assert.That(plan.ScalarBytes, Is.EqualTo(48));
        // What [Default] says comes with the slot, so a tool's slider starts where the world does.
        Assert.That(plan.Scalars.Select(s => s.Default.X), Is.EqualTo(new[] { 3f, 0f, 0f }));
    }

    [Test]
    public void GpuCountsWhenAndRepeatDispatchIndirectAndLiteralsDirect()
    {
        const string src = """
            inbox float4 rows;
            outbox uint seen[1];
            const uint Lanes = 4;
            uniform uint levels;

            system literal each i < 256 { seen[0] = i; }
            system counted after literal each i < rows.count { seen[0] = i; }
            system gated after counted when levels > 2 once { seen[0] = 7; }
            system rounds after gated repeat r < levels max 31 each i < Lanes * 16 { seen[0] = r; }
            system fixedRounds after rounds repeat r < 6 groups 2 of 64 { seen[0] = r; }
            """;

        SpinePlan plan = SpineBackend.Compile([("counts.xs", src)]);
        Doll1Step Step(string name) => plan.OwnSteps().Single(s => s.Name == name);

        Assert.That(Step("literal").Args, Is.Null);
        Assert.That((Step("literal").DirectX, Step("literal").Rounds), Is.EqualTo((4u, 1)));
        // An inbox's count holds through a frame: its args are batched, worked out with the world's changes.
        Assert.That((Step("counted").Args, Step("counted").Batched), Is.EqualTo(((CompiledShader?)null, true)));
        Assert.That(Step("gated").Args, Is.Not.Null);
        Assert.That((Step("rounds").Args is null, Step("rounds").Rounds), Is.EqualTo((false, 31)));
        Assert.That((Step("fixedRounds").Args, Step("fixedRounds").Rounds, Step("fixedRounds").DirectX), Is.EqualTo(((CompiledShader?)null, 6, 2u)));
        Assert.That(plan.OwnSteps().Select(s => s.Name), Is.EqualTo(new[] { "literal", "counted", "gated", "rounds", "fixedRounds" }));
    }

    [Test]
    public void SystemLocalListsGetTheirOwnSlotsAndAreReadAcrossSystems()
    {
        const string src = """
            const uint MostChunks = 1024;
            component Item { uint primitives; }

            system chunk each entity e (in Item it)
            {
                list uint2 chunks[MostChunks];
                list uint chunkCount[1];
                uint at;
                InterlockedAdd(chunkCount[0], 1u, at);
                if (at < MostChunks) chunks[at] = uint2(e.id, it.primitives);
            }

            system expand after chunk each i in chunk.chunkCount[0] groups of 64
            {
                uint2 c = chunk.chunks[i / 64];
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("chunks.xs", src)]);

        Assert.That(plan.Lists.Select(l => (l.Name, l.Stride, l.Capacity)),
            Is.EqualTo(new[] { ("chunk__chunks", 8, 1024), ("chunk__chunkCount", 4, 1) }));
        Assert.That(plan.OwnSteps().Single(s => s.Name == "expand").Args, Is.Not.Null);
        Assert.That(plan.OwnSteps().Single(s => s.Name == "expand").GroupSizeX, Is.EqualTo(64));
    }

    [Test]
    public void AMergedExpressionReadsAnInboxCount()
    {
        const string src = """
            component Bars { float4 colour; }
            inbox float4 samples;
            system bars_look each fragment px of entity e (in Bars b)
            {
                merge b.colour * float(samples.count) into e.target with blend mix;
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("bars.xs", src)]);

        Assert.That(plan.Shaders.Fragments.Single().Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void PureLibraryImportsResolve()
    {
        const string src = """
            import xanadu.math;
            import xanadu.colour;
            component Swatch { float4 colour; }
            system tint each entity e (inout Swatch s) { s.colour.rgb = saturate(s.colour.rgb); }
            """;

        SpinePlan plan = SpineBackend.Compile([("swatch.xs", src)]);

        Assert.That(plan.OwnSteps().Single().Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void ACornerSystemDrawsAnEntitysDynamicMeshAnInstanceAPrimitive()
    {
        const string src = """
            struct Bar { float4 box; float4 colour; };
            component Bars { uint count; float4 colour; }
            component Look { float soft; }

            system fill each entity e (in Bars bars)
            {
                FrameSlice<Bar> rows = frameArena.alloc<Bar>(bars.count);
                for (uint i = 0; i < bars.count; i++)
                {
                    Bar b = { float4(i * 40.0, 0.0, 30.0, 200.0), bars.colour };
                    rows[i] = b;
                }
                add DynamicMesh(rows) to e;
            }

            system bar_corners each corner c < 6 of Bar b of entity e (in Look look)
            {
                static const float2 at[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
                float2 k = at[c.index];
                c.place(b.box.xy + k * b.box.zw, k, k * b.box.zw, b.box.zw);
            }

            system bar_look each fragment px of entity e (in Look look, in DynamicMesh mesh)
            {
                Bar b = mesh.at<Bar>(px.primId);
                merge b.colour * saturate(look.soft) into e.target with blend mix;
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("bars.xs", src)]);

        Assert.That(plan.Components.Select(c => c.Name), Does.Contain("DynamicMesh").And.Contain("DrawRect"));
        Assert.That(plan.Components.Single(c => c.Name == "DynamicMesh").Stride, Is.EqualTo(16));
        Assert.That(plan.Shaders.Corners.Select(c => (c.Source, c.Name)), Is.EqualTo(new[] { (1, "bar_corners") }));
        Assert.That(plan.Shaders.Corners[0].Shader.Spirv.Length, Is.GreaterThan(20));
        Assert.That(plan.Runtime.Sort.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void BindlessTextureAndArraySamplingCompiles()
    {
        const string src = """
            component Sprite { uint texIdx; uint atlasIdx; uint page; }

            system draw_sprite each fragment px of entity e (in Sprite s)
            {
                float4 a = sampleTexture(s.texIdx, px.uv);
                float4 b = sampleTextureArray(s.atlasIdx, px.uv, s.page);
                merge a * b into e.target with blend mix;
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("sprite.xs", src)]);
        Assert.That(plan.Shaders.Fragments, Has.Count.EqualTo(1));
        Assert.That(plan.Shaders.Fragments[0].Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void CostAndValueMapsCompileWithRangeOutbox()
    {
        const string src = """
            component Tint { float4 colour; }

            system shade each fragment px of entity e (in Tint t)
            {
                float d = length(px.uv - float2(0.5, 0.5));
                merge t.colour * (1.0 - d) into e.target with blend mix;
            }
            """;

        SpinePlan cost = SpineBackend.Compile([("tint.xs", src)], SpineInstrumentation.Cost());
        Assert.That(cost.Outboxes.Select(o => o.Name), Does.Contain(FrameRanges.List));
        Assert.That(cost.Doll1Steps.Select(s => s.Name), Does.Contain("xanaduRangesRoll"));
        Assert.That(cost.Shaders.Fragments[0].Shader.Spirv.Length, Is.GreaterThan(20));

        SpinePlan val = SpineBackend.Compile([("tint.xs", src)], SpineInstrumentation.Value("d"));
        Assert.That(val.Outboxes.Select(o => o.Name), Does.Contain(FrameRanges.List));
        Assert.That(val.Doll1Steps.Select(s => s.Name), Does.Contain("xanaduRangesRoll"));
        Assert.That(val.Shaders.Fragments[0].Shader.Spirv.Length, Is.GreaterThan(20));
    }
}
