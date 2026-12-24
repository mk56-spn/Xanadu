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

            system integrate
                each entity e (inout Crate b)
            {
                b.radius = b.radius + 0.01;
            }

            system finalize after integrate
                each entity e (in Crate b, out Summary s)
            {
                s.value = b.radius * 2.0;
            }

            system box_mesh
                each meshlet m (3 corners, 1 triangle) of entity e (in Crate b)
            {
                raster m;
            }

            system frosted_box
                each fragment px of entity e (in Crate b)
                reads backdrop
            {
                float3 behind = backdrop.sampleLod(px.screenUv, 2.0).rgb;
                merge float4(lerp(behind, b.tint.rgb, b.tint.a), 1.0) into e.target with blend mix;
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("scene.xs", src)]);

        Assert.That(plan.Components.Select(c => c.Name), Is.EquivalentTo(new[] { "DrawRect", "DrawTurn", "DynamicMesh", "Crate", "Summary" }.Concat(SpineLinks.All.Select(l => l.Name))));

        Assert.That(plan.OwnSteps(), Has.Count.EqualTo(2));
        Assert.That(plan.OwnSteps()[0].Name, Is.EqualTo("integrate"));
        Assert.That(plan.OwnSteps()[1].Name, Is.EqualTo("finalize"));
        Assert.That(plan.OwnSteps()[0].Shader.Spirv.Length, Is.GreaterThan(20));
        Assert.That(plan.OwnSteps()[1].Shader.Spirv.Length, Is.GreaterThan(20));

        // Components live in the world buffer's heaps: SPIR-V access inspection sees integrate write it and finalize read it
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
    public void ParsesStencilModeAndSeparatesSystemsFromFragments()
    {
        const string sysFile = """
            module test_sys;
            public component MaskShape { float4 col; }
            """;
        const string fragFile = """
            module test_frag;
            [Stencil(Volume)]
            system mask_write
                each fragment px of entity e (in MaskShape m)
            {
                merge m.col into e.target;
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("test_sys.xs", sysFile), ("test_frag.xs", fragFile)]);
        Assert.That(plan.Shaders.Fragments, Has.Count.EqualTo(1));
        Assert.That(plan.Shaders.Fragments[0].Stencil, Is.EqualTo(XSlang.Compiler.SpineStencilMode.Volume));
        Assert.That(plan.Shaders.Fragments[0].Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void CompilesTransitiveUseImportsAcrossModules()
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"spine-use-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "leaf.xs"), """
                module leaf;
                public component LeafData { float4 tint; }
                system leaf_tick each entity e (inout LeafData d) { d.tint.w = 1.0; }
                """);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "mid.xs"), """
                module mid;
                use leaf;
                public component MidPanel { float radius; }
                system mid_mesh each meshlet m (3 corners, 1 triangle) of entity e (in MidPanel p) { raster m; }
                system mid_frost each fragment px of entity e (in LeafData d) reads backdrop
                {
                    float3 bg = backdrop.sampleLod(px.screenUv, 1.0).rgb;
                    merge float4(bg * d.tint.rgb, 1.0) into e.target with blend mix;
                }
                """);
            const string app = """
                use mid;
                system app_tick once { float t = time; }
                system app_look each fragment px of entity e (in MidPanel p)
                {
                    merge float4(1.0, 1.0, 1.0, 1.0) into e.target;
                }
                """;

            SpinePlan plan = SpineModules.CompileWithImports([("app.xs", app)], dir);

            Assert.That(plan.Components.Select(c => c.Name), Does.Contain("LeafData"));
            Assert.That(plan.Components.Select(c => c.Name), Does.Contain("MidPanel"));
            Assert.That(plan.OwnSteps().Count, Is.EqualTo(2));
            Assert.That(plan.Shaders.Geometry.Count, Is.EqualTo(1));
            Assert.That(plan.Shaders.Fragments.Count, Is.EqualTo(2));
            Assert.That(plan.Shaders.Fragments.Any(f => f.ReadsBackdrop), Is.True);
            foreach (Doll1Step step in plan.OwnSteps())
                Assert.That(step.Shader.Spirv.Length, Is.GreaterThan(20));
            foreach (FragmentShaderEntry frag in plan.Shaders.Fragments)
                Assert.That(frag.Shader.Spirv.Length, Is.GreaterThan(20));
        }
        finally
        {
            System.IO.Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void LowersSpawnAddRemoveDespawnArenaAndMaterialRefToValidSpirv()
    {
        const string src = """
            component Panel {
                float4 tint;
                float radius;
            }

            tag Active;

            system setup_world once
            {
                let mat = spawn;
                add Panel(tint: float4(0.2, 0.4, 0.8, 0.5), radius: 12.0) to mat;

                let btn = spawn;
                add Active to btn;
                add Target(FinalFrame) to btn;
                add MaterialRef(mat) to btn;

                FrameSlice<float4> scratch = frameArena.alloc<float4>(16);
                scratch[0] = float4(1.0, 2.0, 3.0, 4.0);

                if (btn is none)
                    return;

                remove Active from btn;
                despawn btn;
            }

            system panel_frag
                each fragment px of entity e (in Panel p)
                reads backdrop
            {
                float3 behind = backdrop.sampleLod(px.screenUv, 2.0).rgb;
                float4 surf = sampleSurface(FinalFrame, px.uv);
                merge float4(lerp(behind, p.tint.rgb, p.tint.a) + surf.rgb * 0.01, 1.0) into e.target with blend mix;
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("full_lower.xs", src)]);
        Assert.That(plan.OwnSteps(), Has.Count.EqualTo(1));
        Assert.That(plan.OwnSteps()[0].Shader.Spirv.Length, Is.GreaterThan(20));
        Assert.That(plan.Shaders.Fragments, Has.Count.EqualTo(1));
        Assert.That(plan.Shaders.Fragments[0].Shader.Spirv.Length, Is.GreaterThan(20));
    }
}
