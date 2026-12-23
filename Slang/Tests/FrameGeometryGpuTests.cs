using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Geometry on the GPU (Docs/xslang/frame-lists.md §5.1): meshlets, corners of a mesh's primitives, and what pairs one with a look.</summary>
[TestFixture]
public sealed class FrameGeometryGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // Every shape is a run of pixels on an 8x1 strip. Slot 0: meshlets, a pixel each, how many from the entity. Slot 1: a mesh's
    // two primitives. Slot 2: the same mesh without the tag the corners ask for, so nothing.
    private const string World = """
        pool Surface strip[3] { format: r32f, size: (8, 1), life: one_frame };
        component Run { uint first; uint count; }
        component Ink { float ink; }
        component Table { float pad; float rows[4]; }
        tag Barred;
        struct BarRow { float2 at; float ink; };
        singleton Probe { uint frames; }
        prefab Meshed { DynamicMesh; Ink(1.0); Table; DrawOrder(0); }

        void Start()
        {
            Table t = {};
            t.rows[2] = 2.0;
            cmd.Spawn(Run(2, 3), Ink(5.0), Target(strip.slot(0)), DrawOrder(0));
            cmd.Spawn(Meshed, t, Barred, Target(strip.slot(1)));
            cmd.Spawn(Meshed, t, Target(strip.slot(2)));
        }
        void Frame() { MakeMesh(); }
        void MakeMesh(ref DynamicMesh mesh)
        {
            FrameSlice<BarRow> rows = frameArena.alloc<BarRow>(2);
            for (uint i = 0; i < 2; i++) {
                BarRow row;
                row.at = float2(i * 4, 0);
                row.ink = i + 1;
                rows[i] = row;
            }
            mesh = DynamicMesh(rows);
        }

        uint runLength(Run r) { return r.count; }

        [Meshlet(4, 2, runLength(r))]
        void PlaceRun(Meshlet m, in Run r)
        {
            m.setCounts(4, 2);
            if (m.thread < 4) {
                float2 uv = float2(m.thread & 1, m.thread >> 1);
                float x = (r.first + m.part + uv.x) / 4.0 - 1;
                m.setCorner(m.thread, float4(x, 1 - 2 * uv.y, 0, 1), uv);
            }
            if (m.thread == 0) {
                m.setTriangle(0, 0, 1, 3);
                m.setTriangle(1, 0, 3, 2);
            }
        }

        [Corners(6)]
        void PlaceBar(Corner c, BarRow bar, in Table t, Barred)
        {
            static const float2 corners[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
            float2 uv = corners[c.index], size = float2(t.rows[2], 1);
            c.place(bar.at + uv * size, uv, uv * size, size);
            if (uv.x > 2) return;
        }

        colour RunLook(in Run r, in Ink k, Pixel px) { return float4(k.ink + px.primId, 0, 0, 1); }
        colour BarLook(in DynamicMesh mesh, in Table t, Barred, Pixel px) { return float4(mesh.at<BarRow>(px.primId).ink * 10, 0, 0, 1); }
        """;

    [Test]
    public void GeometryDrawsWhatItsLooksShow() => FrameProbe.Play(SpineBackend.CompileFrames([("geometry.xs", World)]), world =>
    {
        world.Run(2);
        float[] Strip(int i)
        {
            world.World.Bridge.RequestSurface("strip", i);
            world.Run();
            return MemoryMarshal.Cast<byte, float>(world.World.Bridge.TakeSurface("strip")!.Texels).ToArray();
        }

        Assert.That(Strip(0), Is.EqualTo(new[] { 0f, 0f, 5f, 6f, 7f, 0f, 0f, 0f }));
        Assert.That(Strip(1), Is.EqualTo(new[] { 10f, 10f, 0f, 0f, 20f, 20f, 0f, 0f }));
        Assert.That(Strip(2), Is.EqualTo(new float[8]));
    });

    [Test]
    public void PrimitivesNeedNoRows() => FrameProbe.Play(SpineBackend.CompileFrames([("counted.xs", """
        pool Surface strip[1] { format: r32f, size: (4, 1), life: one_frame };
        tag Dots;
        singleton Probe { uint frames; }
        void Start() { cmd.Spawn(DynamicMesh(3), Dots, DrawOrder(0), Target(strip.slot(0))); }
        void Frame() { Count(); }
        void Count() { Probe.frames++; }

        [Corners(6)]
        void PlaceDot(Corner c, Dots)
        {
            static const float2 corners[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
            float2 uv = corners[c.index];
            c.place(float2(c.primitive, 0) + uv, uv, uv, float2(1, 1));
        }

        colour DotLook(DynamicMesh, Dots, Pixel px) { return float4(px.primId + 1, 0, 0, 1); }
        """)]), world =>
    {
        world.Run(2);
        world.World.Bridge.RequestSurface("strip", 0);
        world.Run();
        Assert.That(MemoryMarshal.Cast<byte, float>(world.World.Bridge.TakeSurface("strip")!.Texels).ToArray(), Is.EqualTo(new[] { 1f, 2f, 3f, 0f }));
    });

    [Test]
    public void ALookFiltersByABareComponent() => FrameProbe.Play(SpineBackend.CompileFrames([("filters.xs", """
        pool Surface strip[1] { format: r32f, size: (4, 1), life: one_frame };
        component Ink { float ink; }
        component Lit { uint n; }
        component Hidden { uint n; }
        singleton Probe { uint frames; }
        void Start()
        {
            cmd.Spawn(DrawRect(float4(0, 0, 1, 1)), Ink(1.0), Lit(1), Target(strip.slot(0)));
            cmd.Spawn(DrawRect(float4(1, 0, 1, 1)), Ink(2.0), Target(strip.slot(0)));
            cmd.Spawn(DrawRect(float4(2, 0, 1, 1)), Ink(3.0), Lit(1), Hidden(1), Target(strip.slot(0)));
        }
        void Frame() { Count(); }
        void Count() { Probe.frames++; }
        colour InkLook(in Ink k, Lit, !Hidden, Pixel px) { return float4(k.ink, 0, 0, 1); }
        """)]), world =>
    {
        world.Run(2);
        world.World.Bridge.RequestSurface("strip", 0);
        world.Run();
        Assert.That(MemoryMarshal.Cast<byte, float>(world.World.Bridge.TakeSurface("strip")!.Texels).ToArray(), Is.EqualTo(new[] { 1f, 0f, 0f, 0f }));
    });
}
