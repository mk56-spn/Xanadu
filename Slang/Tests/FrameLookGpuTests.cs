using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Looks, and <c>Count&lt;T&gt;()</c>, on the GPU (Docs/xslang/frame-lists.md §5.1, §5.3).</summary>
[TestFixture, NonParallelizable]
public sealed class FrameLookGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // Two 4×1 images. The first has both bars, the second drawn over the first by its order; the second one bar.
    private const string Strips = """
        pool Surface strip[2] { format: r32f, size: (4, 1), life: one_frame };
        component Place { float at; }
        prefab Bar { DrawRect(float4(0, 0, 4, 1)); Place; DrawOrder(0); }
        prefab Over : Bar { DrawOrder(1); DrawRect(float4(2, 0, 2, 1)); }
        singleton Theme { float lift; }
        singleton Probe { uint frames; }

        void Start() { Make(); }
        void Make()
        {
            cmd.Spawn(Over, Target(strip.slot(0u)), Place(20.0));
            cmd.Spawn(Bar, Target(strip.slot(0u)), Place(10.0));
            cmd.Spawn(Bar, Target(strip.slot(1u)), Place(30.0));
        }
        void Frame() { Lift(); }
        void Lift() { Theme.lift += 0.25; Probe.frames++; }

        colour BarLook(Bar b, !Over, Pixel px)
        {
            // Two returns, each the look's colour.
            if (px.uv.x < 0.25) return float4(1.0, 0.0, 0.0, 1.0);
            return float4(b.at + Theme.lift, 0.0, 0.0, 1.0);
        }
        [Blend(Add)] colour OverLook(in Place place, Over, Pixel px) { return float4(place.at, 0.0, 0.0, 1.0); }
        """;

    [Test]
    public void ALookDrawsItsEntitiesAfterTheFrame() => FrameProbe.Play(SpineBackend.CompileFrames([("looks.xs", Strips)]), world =>
    {
        world.Run(2);
        float[] Strip(int i)
        {
            world.World.Bridge.RequestSurface("strip", i);
            world.Run();
            return MemoryMarshal.Cast<byte, float>(world.World.Bridge.TakeSurface("strip")!.Texels).ToArray();
        }

        // The third frame's own lift, 0.75, then the fourth's.
        Assert.That(Strip(0), Is.EqualTo(new[] { 1f, 10.75f, 30.75f, 30.75f }));
        Assert.That(Strip(1), Is.EqualTo(new[] { 1f, 31f, 31f, 31f }));
    });

    // Straight colour at an alpha of a quarter, drawn on two empty images: once mixed, twice added.
    private const string Alphas = """
        pool Surface strip[2] { format: rgba32f, size: (1, 1), life: one_frame };
        tag Mixed;
        tag Added;
        prefab Bar { DrawRect(float4(0, 0, 1, 1)); DrawOrder(0); }
        singleton Probe { uint frames; }

        void Start() { Make(); }
        void Make()
        {
            cmd.Spawn(Bar, Mixed, Target(strip.slot(0u)));
            cmd.Spawn(Bar, Added, Target(strip.slot(1u)));
            cmd.Spawn(Bar, Added, Target(strip.slot(1u)));
        }
        void Frame() { Tick(); }
        void Tick() { Probe.frames++; }

        colour MixedLook(Mixed, Pixel px) { return float4(1.0, 0.0, 0.0, 0.25); }
        [Blend(Add)] colour AddedLook(Added, Pixel px) { return float4(1.0, 0.0, 0.0, 0.25); }
        """;

    [Test]
    public void AlphaScalesTheColourAndNotItself() => FrameProbe.Play(SpineBackend.CompileFrames([("alphas.xs", Alphas)]), world =>
    {
        world.Run(2);
        float[] Strip(int i)
        {
            world.World.Bridge.RequestSurface("strip", i);
            world.Run();
            return MemoryMarshal.Cast<byte, float>(world.World.Bridge.TakeSurface("strip")!.Texels).ToArray();
        }

        Assert.That(Strip(0), Is.EqualTo(new[] { 0.25f, 0f, 0f, 0.25f }));
        Assert.That(Strip(1), Is.EqualTo(new[] { 0.5f, 0f, 0f, 0.5f }));
    });

    // A component with an array reaches its look where it is: by field, copied whole, given to a helper, through a prefab's
    // name, and from the entity's material when it has none itself.
    private const string Tables = """
        pool Surface strip[3] { format: r32f, size: (4, 1), life: one_frame };
        component Table { uint pad; float rows[4]; float scale = 2.0; }
        component Place { float at; }
        prefab Bar { DrawRect(float4(0, 0, 4, 1)); Place; DrawOrder(0); }
        prefab Full : Bar { Table; }
        singleton Probe { uint frames; }

        void Start() { Make(); }
        void Make()
        {
            Table t = {};
            for (uint i = 0u; i < 4u; i++) t.rows[i] = float(i + 1u);
            Table lent = t;
            lent.scale = 3.0;
            cmd.Spawn(Full, t, Target(strip.slot(0u)), Place(10.0));
            Entity material = cmd.Spawn(lent);
            cmd.Spawn(Bar, MaterialRef(material), Target(strip.slot(1u)), Place(20.0));
            cmd.Spawn(Full, t, Target(strip.slot(2u)), Place(30.0));
        }
        void Frame() { if (Probe.frames < 100u) Tick(); }
        void Tick() { Probe.frames++; }

        float total(Table t) { return t.rows[0] + t.rows[3]; }
        float firstOf(Table* t) { return t.rows[0]; }
        colour TableLook(in Table t, in Place place, Pixel px)
        {
            uint i = uint(px.uv.x * 4.0);
            Table whole = t;
            if (i == 3u) return float4(total(t) + whole.rows[1], 0.0, 0.0, 1.0);
            return float4(place.at + (i == 0u ? firstOf(t) : t.rows[i]) * t.scale, 0.0, 0.0, 1.0);
        }
        [Blend(Add)] colour NamedLook(Full f, Pixel px) { return float4(f.rows[uint(px.uv.x * 4.0)] * 100.0, 0.0, 0.0, 1.0); }
        """;

    [Test]
    public void ALookReadsAnArrayWhereItIs() => FrameProbe.Play(SpineBackend.CompileFrames([("tables.xs", Tables)]), world =>
    {
        world.Run(2);
        float[] Strip(int i)
        {
            world.World.Bridge.RequestSurface("strip", i);
            world.Run();
            return MemoryMarshal.Cast<byte, float>(world.World.Bridge.TakeSurface("strip")!.Texels).ToArray();
        }

        Assert.That(Strip(0), Is.EqualTo(new[] { 112f, 214f, 316f, 407f }));
        Assert.That(Strip(1), Is.EqualTo(new[] { 23f, 26f, 29f, 7f }), "its material's");
        Assert.That(Strip(2), Is.EqualTo(new[] { 132f, 234f, 336f, 407f }));
    });

    private const string Counted = """
        component Health { uint hp; }
        tag Hurt;
        prefab Body { Health(10u); }
        singleton Probe { uint made; uint several; uint few; uint threads; uint hurt; uint after; }

        void Frame()
        {
            if (Probe.made == 0u) Make();
            if (Count<Body>() > 20u) Several(); else Few();
            Each();
            if (Count<Hurt>() == 0u) Wound();
            if (Count<Hurt>() == 12u && Count<Health>() == 40u) After();
        }
        [Threads(40)] void Make(uint i) { Probe.made++; if (i < 12u) cmd.Spawn(Body); else cmd.Spawn(Body, Health(i)); }
        void Several() { Probe.several++; }
        void Few() { Probe.few++; }
        [Threads(Count<Body>() + Probe.made)] void Each(uint i) { Probe.threads++; }
        void Wound(Entity e, in Health h) { if (h.hp == 10u || h.hp > 28u) { if (h.hp == 10u) cmd.Add(e, Hurt); } }
        void After() { Probe.after++; Probe.hurt = 1u; }
        """;

    [Test]
    public void AConditionCountsWhatTheCallsBeforeItMade()
    {
        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("counts.xs", Counted)]), frames: 2);
        Assert.That(probe, Is.EqualTo(new uint[] { 40, 2, 0, 160, 1, 2 }));
    }
}
