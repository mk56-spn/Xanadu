using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>A target drawn with more quads, or a mesh with more meshlets, than a new world has room for: the room grows and all are drawn.</summary>
[TestFixture, NonParallelizable]
public sealed class SpineDrawGrowGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const int Quads = 20000, Parts = 9000;

    // A quad a pixel on one sheet; one entity's meshlets, a pixel each, on the other.
    private static readonly string World = $$"""
        pool Surface sheet[1] { format: r32f, size: (200, 200), life: one_frame };
        pool Surface mesh[1] { format: r32f, size: (100, 100), life: one_frame };
        component Run { uint count; }
        tag Dot;
        singleton Probe { uint frames; }

        void Start()
        {
            for (uint i = 0; i < {{Quads}}; i++)
                cmd.Spawn(DrawRect(float4(i % 200, i / 200, 1, 1)), Dot, Target(sheet.slot(0)), DrawOrder(i));
            cmd.Spawn(Run({{Parts}}), Target(mesh.slot(0)), DrawOrder(0));
        }
        void Frame() {}

        [Meshlet(4, 2, r.count)]
        void PlaceRun(Meshlet m, in Run r)
        {
            m.setCounts(4, 2);
            if (m.thread < 4) {
                float2 uv = float2(m.thread & 1, m.thread >> 1);
                float2 at = (float2(m.part % 100, m.part / 100) + uv) / 50 - 1;
                m.setCorner(m.thread, float4(at.x, -at.y, 0, 1), uv);
            }
            if (m.thread == 0) {
                m.setTriangle(0, 0, 1, 3);
                m.setTriangle(1, 0, 3, 2);
            }
        }

        colour DotLook(in DrawRect d, Dot, Pixel px) { return float4(1, 0, 0, 1); }
        colour RunLook(in Run r, Pixel px) { return float4(1, 0, 0, 1); }
        """;

    [Test]
    public void DrawsAndMeshletsPastTheirRoomAreDrawnOnceItGrows() => FrameProbe.Play(SpineBackend.CompileFrames([("grow.xs", World)]), world =>
    {
        world.Run(8);
        int Lit(string surface)
        {
            world.World.Bridge.RequestSurface(surface, 0);
            world.Run();
            return MemoryMarshal.Cast<byte, float>(world.World.Bridge.TakeSurface(surface)!.Texels).ToArray().Count(texel => texel == 1f);
        }

        Assert.That(Lit("sheet"), Is.EqualTo(Quads));
        Assert.That(Lit("mesh"), Is.EqualTo(Parts));
        SpineGauge Cap(string name) => world.World.Gauges!.Caps.Single(cap => cap.Name == name);
        Assert.That(Cap("draws"), Is.EqualTo(Cap("draws") with { Used = Quads, Cap = 32768 }));
        Assert.That(Cap("meshlets"), Is.EqualTo(Cap("meshlets") with { Used = Parts, Cap = 16384 }));
    });
}
