using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

[TestFixture]
public sealed class SpineBackendTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void Compiles3DollSpineProgramToSpirvAndOrdersSteps()
    {
        const string src = """
            component Crate {
                float4 tint;
                float radius;
            }

            component Summary {
                float value;
            }

            void Frame() { Integrate(); Finish(); }
            void Integrate(ref Crate b) { b.radius = b.radius + 0.01; }
            void Finish(in Crate b, out Summary s) { s.value = b.radius * 2.0; }

            [Meshlet(3, 1, 1)] void BoxMesh(Meshlet m, Entity e, in Crate b) { m.setCounts(0, 0); }

            colour FrostedBox(in Crate b, in Backdrop backdrop, Pixel px)
            {
                float3 behind = backdrop.sampleLod(px.screenUv, 2.0).rgb;
                return float4(lerp(behind, b.tint.rgb, b.tint.a), 1.0);
            }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("scene.xs", src)]);

        Assert.That(plan.Components.Select(c => c.Name), Is.EquivalentTo(new[] { "DrawRect", "Crate", "Summary" }.Concat(SpineLinks.All.Select(l => l.Name))));

        Assert.That(plan.OwnSteps(), Has.Count.EqualTo(2));
        Assert.That(plan.OwnSteps()[0].Name, Is.EqualTo("Integrate__0"));
        Assert.That(plan.OwnSteps()[1].Name, Is.EqualTo("Finish__0"));
        Assert.That(plan.OwnSteps()[0].Shader.Spirv.Length, Is.GreaterThan(20));
        Assert.That(plan.OwnSteps()[1].Shader.Spirv.Length, Is.GreaterThan(20));

        // Components live in the world buffer's heaps: SPIR-V access inspection sees Integrate write it and Finish read it
        Assert.That(plan.OwnSteps()[0].WritesSlots, Does.Contain(SpinePlan.WorldSlot));
        Assert.That(plan.OwnSteps()[1].ReadsSlots, Does.Contain(SpinePlan.WorldSlot));

        Assert.That(plan.Shaders.Geometry, Has.Count.EqualTo(1));
        Assert.That(plan.Shaders.Geometry[0].Shader.Spirv.Length, Is.GreaterThan(20));

        Assert.That(plan.Shaders.Fragments, Has.Count.EqualTo(1));
        Assert.That(plan.Shaders.Fragments[0].ReadsBackdrop, Is.True);
        Assert.That(plan.Shaders.Fragments[0].Stencil, Is.EqualTo(XSlang.Compiler.SpineStencilMode.None));
        Assert.That(plan.Shaders.Fragments[0].Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void LowersSpawnAddRemoveDeleteArenaAndMaterialRefToValidSpirv()
    {
        const string src = """
            component Panel {
                float4 tint;
                float radius;
            }

            tag Active;

            void Frame() { SetupWorld(); }
            void SetupWorld()
            {
                Entity mat = cmd.Spawn(Panel(tint: float4(0.2, 0.4, 0.8, 0.5), radius: 12.0));
                Entity btn = cmd.Spawn(Active, Target(FinalFrame), MaterialRef(mat));
                FrameSlice<float4> scratch = frameArena.alloc<float4>(16);
                scratch[0] = float4(1.0, 2.0, 3.0, 4.0);
                if (btn == ENTITY_NONE) return;
                cmd.Remove(btn, Active);
                cmd.Delete(btn);
            }

            colour PanelLook(in Panel p, in Backdrop backdrop, Pixel px)
            {
                float3 behind = backdrop.sampleLod(px.screenUv, 2.0).rgb;
                float4 surf = sampleSurface(FinalFrame, px.uv);
                return float4(lerp(behind, p.tint.rgb, p.tint.a) + surf.rgb * 0.01, 1.0);
            }
            """;

        SpinePlan plan = SpineBackend.CompileFrames([("full_lower.xs", src)]);
        Assert.That(plan.OwnSteps(), Has.Count.EqualTo(1));
        Assert.That(plan.OwnSteps()[0].Shader.Spirv.Length, Is.GreaterThan(20));
        Assert.That(plan.Shaders.Fragments, Has.Count.EqualTo(1));
        Assert.That(plan.Shaders.Fragments[0].Shader.Spirv.Length, Is.GreaterThan(20));
    }
}
