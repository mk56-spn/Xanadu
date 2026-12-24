using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// The entities that have a component or tag read out as rows (<see cref="SpineKindRows"/>), for DATA: an IDE build hands
/// back a window of them, each its entity's id and the component's values, only in a frame the host asks for it.
/// </summary>
[TestFixture]
public sealed class SpineKindRowsGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // 1500 entities with a Speck, every third Odd (so two archetypes), and one Odd without a Speck.
    private const string Source = """
        component Speck { float2 at; int mark; }
        tag Odd;

        void Start() { Fill(); }
        [Threads(1501)] void Fill(uint i)
        {
            Entity e = cmd.Spawn();
            if (i < 1500) cmd.Add(e, Speck(float2(float(i), 0.5), -int(i)));
            if (i % 3 == 0) cmd.Add(e, Odd);
        }
        void Frame() { }
        """;

    [Test]
    public void AKindsEntitiesComeBackAWindowAtATime()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("kinds.xs", Source)], watch: true);
        Assert.That(SpineKindRows.In(SpineBackend.CompileFrames([("kinds.xs", Source)])), Is.False, "a game build has none");
        SpineRowSource speck = SpineRows.Find(plan, "Speck")!, odd = SpineRows.Find(plan, "Odd")!;
        GpuSpine.Require().Run(plan, device =>
        {
            using Texture target = Texture.Create2D(device, "spine:kinds-test-target", 16, 16, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            long run = 0;
            void Frame()
            {
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run / 240f, 1f / 240f, 0f));
                device.WaitForFence(device.SubmitAndAcquireFence(commands));
                world.Listen(run++);
            }
            (long First, long Total, byte[] Rows) Request(SpineRowSource of, uint number, uint first)
            {
                uint kind = (uint)of.Kind!.Value;
                world.Bridge.SetScalar(SpineKindRows.Request, in number);
                world.Bridge.SetScalar(SpineKindRows.Kind, in kind);
                world.Bridge.SetScalar(SpineKindRows.First, in first);
                world.Bridge.RequestBuffer(of.Requested);
                Frame();
                byte[] bytes = world.Bridge.TakeBuffer(of.Requested)!;
                Assert.That(SpineKindRows.Read(bytes, number + 1, of.Stride), Is.Null, "another ask's answer");
                return SpineKindRows.Read(bytes, number, of.Stride)!.Value;
            }
            Frame();
            Frame();

            var marks = new List<int>();
            var ids = new HashSet<uint>();
            var order = new List<uint>();
            for (uint first = 0; first < 1500;)
            {
                var window = Request(speck, first + 1, first);
                Assert.That((window.First, window.Total), Is.EqualTo(((long)first, 1500L)));
                int stride = speck.Layout.Stride, rows = window.Rows.Length / stride;
                Assert.That(rows, Is.EqualTo(Math.Min(1500 - (int)first, SpineKindRows.WindowRows(speck.Stride))));
                for (int r = 0; r < rows; r++)
                {
                    ReadOnlySpan<byte> row = window.Rows.AsSpan(r * stride, stride);
                    ids.Add(MemoryMarshal.Read<uint>(row));
                    order.Add(MemoryMarshal.Read<uint>(row));
                    int mark = MemoryMarshal.Read<int>(row[speck.Layout.Fields.Single(f => f.Name == "mark").Offset..]);
                    float at = MemoryMarshal.Read<float>(row[speck.Layout.Fields.Single(f => f.Name == "at").Offset..]);
                    Assert.That(at, Is.EqualTo(-mark));
                    marks.Add(-mark);
                }
                first += (uint)rows;
            }
            Assert.That(marks.Order(), Is.EqualTo(Enumerable.Range(0, 1500)), "every entity once, over both archetypes");
            Assert.That(ids, Has.Count.EqualTo(1500));
            Assert.That(order, Is.Ordered, "by id, whatever archetype each is in");

            var tagged = Request(odd, 9000, 0);
            uint[] has = MemoryMarshal.Cast<byte, uint>(tagged.Rows).ToArray();
            Assert.That(tagged.Total, Is.EqualTo(501));
            Assert.That(has.Distinct().Count(), Is.EqualTo(501));
            Assert.That(has.Count(ids.Contains), Is.EqualTo(500), "one has the tag and no Speck");
            Assert.That(Request(odd, 9001, 5000).Rows, Is.Empty, "a window past the end");
            return 0;
        });
    }

    private const string Counted = """
        component Speck { int mark; }

        void Start() { Setup(); }
        void Setup() { cmd.Spawn(Speck(0)); }
        void Frame() { Before(); Tally(); }
        void Before() { }
        void Tally(ref Speck s) { s.mark += 1; }
        """;

    [Test]
    public void AFrameCutAtAStepStillReturnsItsRows()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("cut.xs", Counted)], watch: true);
        SpineRowSource speck = SpineRows.Find(plan, "Speck")!;
        int setup = Array.IndexOf(SpineGraph.Nodes(plan), "Before__0");
        GpuSpine.Require().Run(plan, device =>
        {
            using Texture target = Texture.Create2D(device, "spine:kinds-test-target", 16, 16, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            uint run = 0;
            int Mark(DebugStepCut? cut)
            {
                uint number = run + 1, kind = (uint)speck.Kind!.Value;
                world.Bridge.SetScalar(SpineKindRows.Request, in number);
                world.Bridge.SetScalar(SpineKindRows.Kind, in kind);
                world.Bridge.RequestBuffer(speck.Requested);
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1L, new SpineClock(run, run / 240f, 1f / 240f, 0f), cut);
                device.WaitForFence(device.SubmitAndAcquireFence(commands));
                world.Listen(run++);
                byte[] rows = SpineKindRows.Read(world.Bridge.TakeBuffer(speck.Requested)!, number, speck.Stride)!.Value.Rows;
                return MemoryMarshal.Read<int>(rows.AsSpan(speck.Layout.Fields.Single(f => f.Name == "mark").Offset));
            }
            int before = Mark(null);
            Assert.That(Mark(new DebugStepCut(setup)), Is.EqualTo(before), "cut before the count");
            Assert.That(Mark(null), Is.EqualTo(before + 1));
            return 0;
        });
    }
}
