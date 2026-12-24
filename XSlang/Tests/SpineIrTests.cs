using System.Linq;
using NUnit.Framework;
using XSlang.Compiler;
using XSlang.Frames;

namespace XSlang.Tests;

[TestFixture]
public sealed class SpineIrTests
{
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

        Analysis a = Analysis.Of([("bug.xs", src)]);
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
    public void AProgramOfEveryKindLowers()
    {
        const string game = """
            module health_bar;
            using shapes;

            public component FrostedGlass { float blurLod; float4 tint; }
            public tag Highlighted;
            inbox float4 pointer[16];
            outbox uint2 clicks[32];
            pool Surface panelSurfaces[8] { format: rgba16f, size: (1024, 512), depthStencil: true, life: multi_frame };
            pool Surface backdropMips[2]  { format: rgba16f, size: screen, mips: 7, life: one_frame };
            pool Buffer  trailSlots[2]    { type: float4, rows: 64, file: "tests/trails" };

            void Frame() { Lay(); }
            [Groups(1, 512)] void Lay(uint group, uint thread) { clicks[0] = uint2(group, thread); }
            [Blend(Mix)] colour Frosted(FrostedGlass g, Pixel px, in Backdrop backdrop) { return g.tint; }
            [Meshlet(3, 1, 1)] void Ribbon(Meshlet m, Entity e, FrostedGlass g) { m.setCounts(3, 1); }
            """;

        CompileResult res = FrameCompiler.CompileFrontEnd([("shapes.xs", "module shapes;\n"), ("game.xs", game)], []);
        Assert.That(res.Success, Is.True, string.Join("\n", res.Problems));
        SpineIr ir = res.Ir!;

        // What drawing reads is in every program, before its own components.
        Assert.That(ir.Components[0].Name, Is.EqualTo(DrawBounds.Rect));
        Assert.That((ir.Components[^1].Name, ir.Components[^1].IsPublic), Is.EqualTo(("FrostedGlass", true)));
        Assert.That(ir.Tags.Select(tag => tag.Name), Is.EqualTo(new[] { "FillsTarget", "Highlighted" }));
        Assert.That((ir.Inboxes.Count, ir.Outboxes.Count), Is.EqualTo((1, 1)));

        SpineSurfacePool panel = ir.SurfacePools[0], mips = ir.SurfacePools[1];
        Assert.That((panel.Width, panel.Height, panel.DepthStencil, panel.Life), Is.EqualTo((1024, 512, true, PoolLife.MultiFrame)));
        Assert.That((mips.ScreenSized, mips.Mips), Is.EqualTo((true, 7)));
        SpineBufferPool trail = ir.BufferPools.Single(pool => pool.Name == "trailSlots");
        Assert.That((trail.Count, trail.Rows, trail.File), Is.EqualTo((2, "64", "tests/trails")));

        SpineFragmentSystem look = ir.FragmentSystems.Single();
        Assert.That((look.ReadsBackdrop, look.Merges.Single().Blend), Is.EqualTo((true, MergeBlend.Mix)));
        Assert.That(ir.GeometrySystems.Single().Meshlet.Entity, Is.EqualTo("e"));
        Assert.That(ir.Doll1Systems.Single().Domain, Is.EqualTo(new GroupsDomain("1", "512")));
    }
}
