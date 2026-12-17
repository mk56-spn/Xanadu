using System.Linq;
using NUnit.Framework;
using XSlang.Compiler;

namespace XSlang.Tests;

[TestFixture]
public sealed class SpineIrTests
{
    [Test]
    public void CompileModeSkipsEditorFadeAndPaint()
    {
        const string src = """
            component Box { float2 size; }
            system run once {
                float unusedLocal = 1.0;
            }
            """;

        Analysis compiled = Analysis.Compile([("test.xs", src)]);
        Assert.That(compiled.HasErrors, Is.False);
        Assert.That(compiled.Store.Query<Role>().Count, Is.EqualTo(0));
        Assert.That(compiled.Store.Query().AllTags(Friflo.Engine.ECS.Tags.Get<Fade.NeverUsed>()).Count, Is.EqualTo(0));

        Analysis full = Analysis.Of([("test.xs", src)]);
        Assert.That(full.Store.Query<Role>().Count, Is.GreaterThan(0));
    }

    [Test]
    public void BugFixes_DeclaredLocalCollisionAndShiftRightAssign()
    {
        // Local variable sharing name with a checked declaration must not crash Rule.Declared,
        // and >>= must mark the variable as Word.Changed.
        const string src = """
            inbox float4 ptr[4];
            system check once in ptr {
                uint ptr = 16;
                ptr >>= 1;
            }
            """;

        Analysis a = Analysis.Compile([("bug.xs", src)]);
        Assert.That(a.HasErrors, Is.False);

        bool sawChanged = false;
        foreach (var word in Analysis.Words(a.Files.First()))
        {
            if (word.GetComponent<Lexeme>().Token.Text == "ptr" && word.Tags.Has<Word.Changed>())
                sawChanged = true;
        }
        Assert.That(sawChanged, Is.True);
    }

    [Test]
    public void LowersFull3DollSpineProgramToIr()
    {
        const string fragSrc = """
            module health_bar;
            use ui2d;

            public component FrostedGlass {
                float blurLod;
                float4 tint;
                float cornerRadius;
            }

            public tag Highlighted;

            system frosted_glass
                each fragment px of entity e (in FrostedGlass g)
                reads backdrop
            {
                float3 behind = backdrop.sampleLod(px.screenUv, g.blurLod).rgb;
                merge float4(behind, 1.0) into e.target with blend mix;
                merge float4(1.0, 0.0, 0.0, 1.0) into e.motionSurface;
            }

            struct RibbonVarying { float2 uv; float3 normal; }

            system ribbon_gen
                each meshlet m (64 corners, 96 triangles) of entity e (in FrostedGlass r)
                emits RibbonVarying
            {
                raster m;
            }
            """;

        const string worldSrc = """
            inbox float4 pointer[16];
            outbox uint2 clicks[32];

            pool Surface panelSurfaces[8] { format: rgba16f, size: (1024, 512), depthStencil: true, life: multi_frame };
            pool Surface backdropMips[2]  { format: rgba16f, size: screen, mips: 7, life: one_frame };
            pool Buffer  trailSlots[2]    { type: float4, rows: 64, file: "tests/trails" };

            system ui_layout_fast
                when rowCount <= 512
                groups 1 of 512
            {
                groupshared float4 scratch[512];
            }

            system build_backdrop_mips
                repeat m < 6
                each pixel px in backdropSurf.mip[m + 1]
            {
                px.value = float4(1, 1, 1, 1);
            }
            """;

        CompileResult res = SpineCompiler.CompileFrontEnd([("frag.xs", fragSrc), ("world.xs", worldSrc)]);
        Assert.That(res.Success, Is.True, string.Join("\n", res.Problems));
        SpineIr ir = res.Ir!;

        Assert.That(ir.Modules, Is.EqualTo(["health_bar"]));
        Assert.That(ir.Imports, Is.EqualTo(["ui2d"]));
        // The program has fragments, so the built-in DrawRect joins its own component.
        Assert.That(ir.Components.Select(c => c.Name).First(), Is.EqualTo(XSlang.Compiler.DrawBounds.Rect));
        Assert.That(ir.Components, Has.Count.EqualTo(2));
        Assert.That(ir.Components[1].IsPublic, Is.True);
        Assert.That(ir.Tags.Select(tag => tag.Name), Is.EqualTo(new[] { "FillsTarget", "Highlighted" }));
        Assert.That(ir.Tags[0].IsPublic, Is.True);

        Assert.That(ir.Inboxes, Has.Count.EqualTo(1));
        Assert.That(ir.Outboxes, Has.Count.EqualTo(1));
        Assert.That(ir.SurfacePools, Has.Count.EqualTo(2));
        Assert.That(ir.SurfacePools[0].Width, Is.EqualTo(1024));
        Assert.That(ir.SurfacePools[0].Height, Is.EqualTo(512));
        Assert.That(ir.SurfacePools[0].DepthStencil, Is.True);
        Assert.That(ir.SurfacePools[0].Life, Is.EqualTo(PoolLife.MultiFrame));
        Assert.That(ir.SurfacePools[1].ScreenSized, Is.True);
        Assert.That(ir.SurfacePools[1].Mips, Is.EqualTo(7));
        Assert.That(ir.BufferPools, Has.Count.EqualTo(1));
        Assert.That(ir.BufferPools[0].Count, Is.EqualTo(2));
        Assert.That(ir.BufferPools[0].Rows, Is.EqualTo("64"));
        Assert.That(ir.BufferPools[0].File, Is.EqualTo("tests/trails"));

        Assert.That(ir.FragmentSystems, Has.Count.EqualTo(1));
        Assert.That(ir.FragmentSystems[0].ReadsBackdrop, Is.True);
        Assert.That(ir.FragmentSystems[0].Merges, Has.Count.EqualTo(2));
        Assert.That(ir.FragmentSystems[0].Merges[0].Blend, Is.EqualTo(MergeBlend.Mix));
        Assert.That(ir.FragmentSystems[0].Merges[1].ColorSlot, Is.EqualTo(1));

        Assert.That(ir.GeometrySystems, Has.Count.EqualTo(1));
        Assert.That(ir.GeometrySystems[0].Meshlet.Emits, Is.EqualTo("RibbonVarying"));
        Assert.That(ir.GeometrySystems[0].Meshlet.Entity, Is.EqualTo("e"));

        Assert.That(ir.Doll1Systems, Has.Count.EqualTo(2));
        Assert.That(ir.Doll1Systems[0].Domain, Is.TypeOf<GroupsDomain>());
        Assert.That(ir.Doll1Systems[1].Domain, Is.TypeOf<PixelDomain>());
        Assert.That(ir.Doll1Systems[1].Repeat?.Count, Is.EqualTo("6"));
    }
}
