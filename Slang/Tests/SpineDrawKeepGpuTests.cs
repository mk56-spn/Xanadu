using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Draw prep and the sort on the GPU: a quad with nothing of it on the target takes no draw, and a pass's sorted
/// draws are kept while what they draw is unchanged, then sorted again the frame an order or an entity changes.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineDrawKeepGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // On the probe's 16×16 target: one inside, one half on, two past its sides, one cut away to nothing.
    private const string Culled = """
        prefab Box { DrawRect(float4(2, 2, 4, 4)); }
        singleton Probe { uint frames; }

        void Start() { Make(); }
        void Make()
        {
            cmd.Spawn(Box);
            cmd.Spawn(Box, DrawRect(float4(14, 14, 4, 4)));
            cmd.Spawn(Box, DrawRect(float4(-8, 0, 4, 4)));
            cmd.Spawn(Box, DrawRect(float4(20, 0, 4, 4)));
            cmd.Spawn(Box, DrawRect(float4(0, 0, 4, 4), float4(5, 5, 9, 9)));
        }
        void Frame() { Tick(); }
        void Tick() { Probe.frames++; }

        colour BoxLook(Box b, Pixel px) { return float4(1.0, 0.0, 0.0, 1.0); }
        """;

    [Test]
    public void AQuadOffTheTargetTakesNoDraw() => FrameProbe.Play(SpineBackend.CompileFrames([("culled.xs", Culled)]), world =>
    {
        world.Run(3);
        SpineGauge draws = world.World.Gauges!.Caps.Single(c => c.Name == "draws");
        Assert.That(draws.Used, Is.EqualTo(2L), "the one inside and the one half on");
    });

    // Three bars over one 4×1 strip, each its own value: the highest order is on top. On frame 6 the lowest goes
    // over them all; on frame 11 it is deleted, and the one it covered shows again.
    private const string Ordered = """
        pool Surface strip[1] { format: r32f, size: (4, 1), life: one_frame };
        component Shade { float value; }
        tag Low;
        prefab Bar { DrawRect(float4(0, 0, 4, 1)); Target(strip.slot(0u)); Shade(0.0); DrawOrder(0); }
        singleton Probe { uint frames; }

        void Start() { Make(); }
        void Make()
        {
            cmd.Spawn(Bar, Shade(1.0), DrawOrder(1), Low);
            cmd.Spawn(Bar, Shade(2.0), DrawOrder(2));
            cmd.Spawn(Bar, Shade(3.0), DrawOrder(3));
        }
        void Frame()
        {
            Tick();
            if (Probe.frames == 6u) Raise();
            if (Probe.frames == 11u) Drop();
        }
        void Tick() { Probe.frames++; }
        void Raise(Entity e, Low) { cmd.Add(e, DrawOrder(9)); }
        void Drop(Entity e, Low) { cmd.Delete(e); }

        colour BarLook(in Shade s, Pixel px) { return float4(s.value, 0.0, 0.0, 1.0); }
        """;

    [Test]
    public void AKeptSortIsDoneAgainWhenAnOrderOrAnEntityChanges() => FrameProbe.Play(SpineBackend.CompileFrames([("ordered.xs", Ordered)]), world =>
    {
        float Top()
        {
            world.World.Bridge.RequestSurface("strip", 0);
            world.Run();
            return MemoryMarshal.Cast<byte, float>(world.World.Bridge.TakeSurface("strip")!.Texels)[0];
        }

        world.Run(3);
        Assert.That(Top(), Is.EqualTo(3f), "frame 4, sorted a few frames ago: the highest order on top");
        world.Run(2);
        Assert.That(Top(), Is.EqualTo(1f), "frame 7: the lowest raised over them all");
        world.Run(4);
        Assert.That(Top(), Is.EqualTo(3f), "frame 12: the raised one deleted, the highest left on top again");
    });

    // The same raise, written through the parameter: the component keeps it, and the sort sees it.
    [Test]
    public void AnOrderWrittenInPlaceSortsAgain()
    {
        string written = Ordered.Replace("void Raise(Entity e, Low) { cmd.Add(e, DrawOrder(9)); }",
                "void Raise(ref DrawOrder o, Low) { Probe.before = max(Probe.before, o.order); o.order = 9u; }\n        void Read(in DrawOrder o, Low) { Probe.order = max(Probe.order, o.order); }")
            .Replace("singleton Probe { uint frames; }", "singleton Probe { uint frames; uint before; uint order; uint pad; }")
            .Replace("if (Probe.frames == 11u) Drop();", "Read(); if (Probe.frames == 99u) Drop();");
        Assert.That(written, Does.Contain("o.order = 9u"));
        FrameProbe.Play(SpineBackend.CompileFrames([("ordered.xs", written)]), world =>
        {
            Assert.That(world.Run(4), Is.EqualTo(new uint[] { 4, 0, 1, 0 }));
            uint[] after = world.Run(3);
            world.World.Bridge.RequestSurface("strip", 0);
            world.Run();
            float top = MemoryMarshal.Cast<byte, float>(world.World.Bridge.TakeSurface("strip")!.Texels)[0];
            Assert.Multiple(() =>
            {
                Assert.That(after, Is.EqualTo(new uint[] { 7, 1, 9, 0 }), "the component holds what was written");
                Assert.That(top, Is.EqualTo(1f), "the lowest raised over them all");
            });
        });
    }

    // Pixels are numbered along rows of 1000, and quad k covers pixels k and k + 1, so each pixel shows which of two
    // neighbours was drawn last: every one is its own number only when the whole stream is in order. Sizes inside one
    // block of the sort, at its edge, and over several.
    [TestCase(700, "k", "k * 1237u % Many", TestName = "ManyDrawsGoInOrder(700)")]
    [TestCase(1024, "k", "k * 1237u % Many", TestName = "ManyDrawsGoInOrder(1024)")]
    [TestCase(1025, "k", "k * 1237u % Many", TestName = "ManyDrawsGoInOrder(1025)")]
    [TestCase(5000, "k", "k * 1237u % Many", TestName = "ManyDrawsGoInOrder(5000)")]
    [TestCase(5000, "0u", "k", TestName = "ManyDrawsOfOneOrderGoByEntity(5000)")]
    public void ManyDrawsGoInOrder(int many, string order, string number) => FrameProbe.Play(SpineBackend.CompileFrames([("many.xs", $$"""
        pool Surface strip[1] { format: r32f, size: (1000, {{(many + 999) / 1000}}), life: one_frame };
        const uint Many = {{many}}u;
        component Shade { float value; }
        prefab Bar { DrawRect; Target(strip.slot(0u)); Shade; DrawOrder; }
        singleton Probe { uint frames; }

        void Start()
        {
            for (uint i = 0u; i < Many; i++) {
                uint k = i;
                k = {{number}};
                cmd.Spawn(Bar, DrawRect(float4(float(k % 1000u), float(k / 1000u), 2, 1)), Shade(float(k)), DrawOrder({{order}}));
            }
        }
        void Frame() { Tick(); }
        void Tick() { Probe.frames++; }

        colour BarLook(in Shade s, Pixel px) { return float4(s.value, 0.0, 0.0, 1.0); }
        """)]), world =>
    {
        world.Run(6);
        world.World.Bridge.RequestSurface("strip", 0);
        world.Run();
        float[] texels = MemoryMarshal.Cast<byte, float>(world.World.Bridge.TakeSurface("strip")!.Texels).ToArray();
        Assert.That(texels.Take(many), Is.EqualTo(Enumerable.Range(0, many).Select(k => (float)k)));
    });
}
