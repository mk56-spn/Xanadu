using System;
using System.Linq;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// DATA reads an event's rows and a relation's rows back from a running world (<see cref="SpineRows.Unpack"/>): each
/// answer is its count, then its rows, an event's in the order its consumers read them.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineStreamRowsGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Source = """
        event Hit { uint at; float damage; }
        relation Buff by kind { uint kind; float left; }
        relation Aim by target { Entity target; uint row; }

        system fire each i < 300 { emit Hit(at: i, damage: float(i) * 0.5); }
        system fire_late after fire each i < 3 { emit Hit(at: 1000u + i, damage: 0.0); }
        system take each event h of Hit { float d = h.damage; }
        system make each i < 3 {
            if (frameIndex != 0u) return;
            let e = spawn;
            add Buff(kind: 2u, left: 9.0) to e;
            add Buff(kind: 1u, left: float(i)) to e;
        }
        """;

    [Test]
    public void AnEventsAndARelationsRowsComeBackCounted()
    {
        SpinePlan plan = SpineBackend.Compile([("streams.xs", Source)]);
        SpineRowSource hit = SpineRows.Find(plan, "Hit")!, buff = SpineRows.Find(plan, "Buff")!;
        Assert.That(hit.Layout.Fields.Select(f => f.Name), Is.EqualTo(new[] { "at", "damage" }));
        Assert.That(buff.Layout.Fields.Select(f => f.Name), Is.EqualTo(new[] { "owner", "kind", "left" }));
        Assert.That((hit.ByEntity, buff.ByEntity, hit.Dropped), Is.EqualTo((false, true, false)));
        Assert.That(SpineRows.Find(plan, "Aim")!.Layout.Fields.Select(f => (f.Name, f.Kind)), Is.EqualTo(new[]
        {
            ("owner", ScalarKind.Uint), ("target.id", ScalarKind.Uint), ("target.gen", ScalarKind.Uint), ("row", ScalarKind.Uint),
        }), "an entity in a row is its id and generation, as a pool's is");
        GpuSpine.Require().Run(device =>
        {
            using Texture target = Texture.Create2D(device, "spine:streams-test-target", 16, 16, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            long run = 0;
            (long Rows, byte[] Bytes) Read(SpineRowSource of)
            {
                world.Bridge.RequestBuffer(of.Requested);
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run / 240f, 1f / 240f, 0f));
                device.WaitForFence(device.SubmitAndAcquireFence(commands));
                world.Listen(run++);
                return SpineRows.Unpack(of, world.Bridge.TakeBuffer(of.Requested)!);
            }
            uint Word(byte[] rows, int row, SpineRowSource of, string field) =>
                MemoryMarshal.Read<uint>(rows.AsSpan(row * of.Layout.Stride + of.Layout.Fields.Single(f => f.Name == field).Offset));

            Read(buff);
            (long hits, byte[] hitRows) = Read(hit);
            Assert.That(hits, Is.EqualTo(303));
            uint[] at = [.. Enumerable.Range(0, 303).Select(r => Word(hitRows, r, hit, "at"))];
            Assert.That(at, Is.EqualTo(Enumerable.Range(0, 300).Select(i => (uint)i).Concat([1000u, 1001u, 1002u])),
                "by system, then thread, as consumers read them");

            (long buffs, byte[] buffRows) = Read(buff);
            Assert.That(buffs, Is.EqualTo(6));
            var rows = Enumerable.Range(0, 6).Select(r => (Owner: Word(buffRows, r, buff, "owner"), Kind: Word(buffRows, r, buff, "kind"))).ToArray();
            Assert.That(rows.Select(r => r.Owner).Distinct().Count(), Is.EqualTo(3));
            Assert.That(rows, Is.EqualTo(rows.OrderBy(r => r.Owner).ThenBy(r => r.Kind)), "sorted by owner, then key");
            return 0;
        });
    }
}
