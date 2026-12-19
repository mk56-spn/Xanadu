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
[TestFixture, NonParallelizable]
public sealed class SpineKindRowsGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // 1500 entities with a Speck, every third Odd (so two archetypes), and one Odd without a Speck.
    private const string Source = """
        component Speck { float2 at; int mark; }
        tag Odd;

        system setup each i < 1501 {
            if (frameIndex != 0u) return;
            let e = spawn;
            if (i < 1500u) add Speck(at: float2(float(i), 0.5), mark: -int(i)) to e;
            if (i % 3u == 0u) add Odd to e;
        }
        """;

    [Test]
    public void AKindsEntitiesComeBackAWindowAtATime()
    {
        SpinePlan plan = SpineBackend.Compile([("kinds.xs", Source)], guardLoops: true);
        Assert.That(SpineKindRows.In(SpineBackend.Compile([("kinds.xs", Source)])), Is.False, "a game build has none");
        SpineRowSource speck = SpineRows.Find(plan, "Speck")!, odd = SpineRows.Find(plan, "Odd")!;
        GpuSpine.Require().Run(device =>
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
            (long First, long Total, byte[] Rows) Ask(SpineRowSource of, uint number, uint first)
            {
                uint kind = (uint)of.Kind!.Value;
                world.Bridge.SetScalar(SpineKindRows.Ask, in number);
                world.Bridge.SetScalar(SpineKindRows.Kind, in kind);
                world.Bridge.SetScalar(SpineKindRows.First, in first);
                world.Bridge.AskBuffer(of.Asked);
                Frame();
                byte[] bytes = world.Bridge.TakeBuffer(of.Asked)!;
                Assert.That(SpineKindRows.Read(bytes, number + 1, of.Stride), Is.Null, "another ask's answer");
                return SpineKindRows.Read(bytes, number, of.Stride)!.Value;
            }
            Frame();
            Frame();

            var marks = new List<int>();
            var ids = new HashSet<uint>();
            for (uint first = 0; first < 1500;)
            {
                var window = Ask(speck, first + 1, first);
                Assert.That((window.First, window.Total), Is.EqualTo(((long)first, 1500L)));
                int stride = speck.Layout.Stride, rows = window.Rows.Length / stride;
                Assert.That(rows, Is.EqualTo(Math.Min(1500 - (int)first, SpineKindRows.WindowRows(speck.Stride))));
                for (int r = 0; r < rows; r++)
                {
                    ReadOnlySpan<byte> row = window.Rows.AsSpan(r * stride, stride);
                    ids.Add(MemoryMarshal.Read<uint>(row));
                    int mark = MemoryMarshal.Read<int>(row[speck.Layout.Fields.Single(f => f.Name == "mark").Offset..]);
                    float at = MemoryMarshal.Read<float>(row[speck.Layout.Fields.Single(f => f.Name == "at").Offset..]);
                    Assert.That(at, Is.EqualTo(-mark));
                    marks.Add(-mark);
                }
                first += (uint)rows;
            }
            Assert.That(marks.Order(), Is.EqualTo(Enumerable.Range(0, 1500)), "every entity once, over both archetypes");
            Assert.That(ids, Has.Count.EqualTo(1500));

            var tagged = Ask(odd, 9000, 0);
            uint[] has = MemoryMarshal.Cast<byte, uint>(tagged.Rows).ToArray();
            Assert.That(tagged.Total, Is.EqualTo(501));
            Assert.That(has.Distinct().Count(), Is.EqualTo(501));
            Assert.That(has.Count(ids.Contains), Is.EqualTo(500), "one has the tag and no Speck");
            Assert.That(Ask(odd, 9001, 5000).Rows, Is.Empty, "a window past the end");
            return 0;
        });
    }
}
