using System;
using System.Linq;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Spine;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A fresh Spine world's GPU buffers start defined: none of the values an authored shader can read holds what an
/// earlier world on the same device left in a reused allocation (Docs/xslang/spine.md §8).
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineStaleInitGpuTests
{
    private readonly record struct Row(uint X, uint Y, uint Z, uint W);

    private const uint Pattern = 0xDEADBEEFu;

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Source = """
        indexed component Team { uint team; }
        relation Buff[8] by kind { uint kind; float left; }
        event Ping { uint mark; }
        tag AccPaint;
        pool Buffer scratch[1] { type: uint, rows: 8 };
        pool Surface acc[1] { format: rgba8, size: (4, 4), life: multi_frame };
        inbox uint testIn;
        outbox uint4 seen[16];
        outbox uint junk[1];
        [Default(0)] uniform uint mode;
        uniform uint plain;
        [Default(9)] uniform uint seed;

        system fill_list once {
            list uint state[2];
            if (mode == 1u) {
                state[0] = 0xA5A5A5A5u;
                state[1] = 0x5A5A5A5Au;
            }
        }

        system fill_buffer each i < 8 {
            if (mode == 1u) scratch[i] = 0xDEADBEEFu;
        }

        system fill_arena once {
            if (mode == 1u) {
                FrameSlice<uint4> a = frameArena.alloc<uint4>(2u);
                a[0] = uint4(0xA5A5A5A5u, 0u, 0u, 0u);
                a[1] = uint4(0x5A5A5A5Au, 0u, 0u, 0u);
            }
        }

        system fill_outbox each i < 1 {
            if (mode == 1u) {
                seen[15] = uint4(0xA5A5A5A5u, 0x5A5A5A5Au, 0u, 0u);
                junk[0] = 0xDEADBEEFu;
            }
        }

        system setup once {
            if (mode != 1u) return;
            let e = spawn;
            add AccPaint to e;
            add DrawRect(rect: float4(0.0, 0.0, 4.0, 4.0)) to e;
            add Target(acc.claim()) to e;
            add Team(team: 7u) to e;
            add Buff(kind: 1u, left: 7.0) to e;
            emit Ping(mark: 0xDEADBEEFu);
        }

        system read_all after fill_list, fill_buffer, fill_arena, fill_outbox, setup each i < 1 {
            seen[0] = uint4(fill_list.state[0], fill_list.state[1], 0u, 0u);
            seen[1] = uint4(testIn[0], testIn.count, 0u, 0u);
            seen[2] = uint4(scratch[0], scratch[7], scratch.count, scratch.rows);
            seen[3] = uint4(plain, seed, mode, 0u);
            FrameSlice<uint4> b = frameArena.alloc<uint4>(2u);
            seen[4] = uint4(b[0].x, b[1].x, b[0].y, b[1].y);
            seen[6] = uint4(indexCount<Team>(7u), uint(indexValueCount<Team>()), 0u, 0u);
            float red = sampleSurface(acc.claim(), float2(0.5, 0.5)).r;
            seen[8] = uint4(uint(red * 255.0 + 0.5), 0u, 0u, 0u);
            seen[9] = uint4(junk[0], 0u, 0u, 0u);
        }

        system on_ping each event p of Ping {
            seen[7] = uint4(p.mark, 0u, 0u, 0u);
        }

        system tick each relation b of Buff of entity e {
            seen[5] = uint4(e.id, b.kind, uint(b.left * 10.0), 1u);
        }

        system paint_acc each fragment px of entity e (in DrawRect d) with AccPaint {
            merge float4(0.5, 0.0, 0.0, 1.0) into e.target;
        }
        """;

    [Test]
    public void AFreshWorldReadsZerosOrDefaultsAfterAReusedWorldFilledEveryBuffer()
    {
        SpinePlan plan = SpineBackend.Compile([("stale.xs", Source)]);
        GpuSpine.Require().Run(plan, device =>
        {
            using Texture target = Texture.Create2D(device, "spine:stale-test-target", 64, 64, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            for (int round = 0; round < 4; round++)
            {
                Row[] filled = Fill(device, plan, target);
                Assert.That(filled[0].X, Is.EqualTo(0xA5A5A5A5u), $"round {round}: world A filled its list");
                Assert.That(filled[1].X, Is.EqualTo(Pattern), $"round {round}: world A sent its inbox rows");
                Assert.That(filled[2].X, Is.EqualTo(Pattern), $"round {round}: world A filled its pool Buffer");
                Assert.That(filled[3], Is.EqualTo(new Row(Pattern, 9u, 1u, 0u)), $"round {round}: world A read its scalars");
                Assert.That(filled[5].W, Is.EqualTo(1u), $"round {round}: world A added a relation");
                Assert.That(filled[6], Is.EqualTo(new Row(1u, 1u, 0u, 0u)), $"round {round}: world A indexed its entity");
                Assert.That(filled[7].X, Is.EqualTo(Pattern), $"round {round}: world A emitted its event");
                Assert.That(filled[8].X, Is.Not.EqualTo(0u), $"round {round}: world A painted its surface and sampled it");
                Assert.That(filled[9].X, Is.EqualTo(Pattern), $"round {round}: world A wrote its outbox");
                Assert.That(filled[15], Is.EqualTo(new Row(0xA5A5A5A5u, 0x5A5A5A5Au, 0u, 0u)), $"round {round}: world A wrote its other outbox");
                Row[] rows = Read(device, plan, target);
                Assert.That(rows, Has.Length.EqualTo(16));
                Row zero = new(0u, 0u, 0u, 0u);
                Assert.That(rows[0], Is.EqualTo(zero), $"round {round}: list rows");
                Assert.That(rows[1], Is.EqualTo(zero), $"round {round}: inbox rows and count");
                Assert.That(rows[2], Is.EqualTo(new Row(0u, 0u, 1u, 8u)), $"round {round}: pool Buffer");
                Assert.That(rows[3], Is.EqualTo(new Row(0u, 9u, 0u, 0u)), $"round {round}: scalars");
                Assert.That(rows[4], Is.EqualTo(zero), $"round {round}: frame arena");
                Assert.That(rows[5], Is.EqualTo(zero), $"round {round}: relations");
                Assert.That(rows[6], Is.EqualTo(zero), $"round {round}: indexes");
                Assert.That(rows[7], Is.EqualTo(zero), $"round {round}: events");
                Assert.That(rows[8], Is.EqualTo(zero), $"round {round}: surface pool");
                Assert.That(rows[9], Is.EqualTo(zero), $"round {round}: outbox row");
                Assert.That(rows[15], Is.EqualTo(zero), $"round {round}: outbox untouched row");
            }
            return 0;
        });
    }

    /// <summary>World A: fills every kind of buffer with a recognisable nonzero pattern, paints its surface, then is disposed.
    /// Two frames, so its second-frame read sees the surface its first frame painted and its changes played back.</summary>
    private static Row[] Fill(GraphicsDevice device, SpinePlan plan, Texture target)
    {
        using ISpineWorld world = SpineWorlds.Create(device);
        world.Load(plan);
        OutboxId<Row> seen = new("seen");
        world.Bridge.ReadOutbox(seen);
        uint one = 1u, pattern = Pattern;
        world.Bridge.SetScalar("mode", in one);
        world.Bridge.SetScalar("plain", in pattern);
        world.Bridge.WriteInbox(new InboxId<uint>("testIn"), 1)[0] = Pattern;
        for (long run = 0; run < 2; run++)
        {
            CommandBuffer commands = device.AcquireCommandBuffer();
            world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run * 0.016f, 0.016f, 0f));
            Fence fence = device.SubmitAndAcquireFence(commands);
            device.WaitForFence(fence);
            world.Listen(run);
        }
        return world.Bridge.ReadOutbox(seen).ToArray();
    }

    /// <summary>World B, same plan on the same device: reads everything back through its own shader on frame 0.</summary>
    private static Row[] Read(GraphicsDevice device, SpinePlan plan, Texture target)
    {
        using ISpineWorld world = SpineWorlds.Create(device);
        world.Load(plan);
        OutboxId<Row> seen = new("seen");
        world.Bridge.ReadOutbox(seen);
        CommandBuffer commands = device.AcquireCommandBuffer();
        world.RunFrame(commands, target, 0, -1, new SpineClock(0, 0f, 1f / 240f, 0f));
        Fence fence = device.SubmitAndAcquireFence(commands);
        device.WaitForFence(fence);
        world.Listen(0);
        return world.Bridge.ReadOutbox(seen).ToArray();
    }
}
