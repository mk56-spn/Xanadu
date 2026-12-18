using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Spine;
using Xanadu.Slang.Spine;
using Xanadu.Storage.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Surface pools and History in snapshots (Docs/xslang/spine.md §12.3): a look accumulating into a multi-frame Surface
/// and a History pool's last-frame copy over frames, snapshotted on the device, spilled to RAM and written to a world
/// file, restores the exact surface bytes.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineSurfaceSnapshotTests
{
    private readonly record struct Row(uint X, uint Y, uint Z, uint W);

    private static readonly OutboxId<Row> Seen = new("seen");

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string AccumSource = """
        pool Surface acc[1] { format: rgba8, size: (4, 4), life: multi_frame };
        pool Surface trail[1] { format: rgba8, size: (4, 4), life: multi_frame, history: true };
        public tag AccPaint;
        public tag TrailPaint;
        outbox uint4 seen[1];

        system sample_surfaces each i < 1 {
            list float last[2];
            float a = 0.0;
            float h = 0.0;
            if (frameIndex > 0u) {
                a = sampleSurface(acc.claim(), float2(0.5, 0.5)).r;
                h = sampleSurface(trail.claim(), float2(0.5, 0.5)).r;
            }
            last[0] = a;
            last[1] = h;
            seen[0] = uint4(uint(a * 255.0 + 0.5), uint(h * 255.0 + 0.5), frameIndex, 0u);
        }

        system setup once {
            list uint state[1];
            if (state[0] != 0u) return;
            let a = spawn;
            add AccPaint to a;
            add DrawRect(rect: float4(0.0, 0.0, 4.0, 4.0)) to a;
            add Target(acc.claim()) to a;
            let t = spawn;
            add TrailPaint to t;
            add DrawRect(rect: float4(0.0, 0.0, 4.0, 4.0)) to t;
            add Target(trail.claim()) to t;
            state[0] = 1u;
        }

        system paint_acc each fragment px of entity e (in DrawRect d) with AccPaint {
            float v = 0.0;
            if (frameIndex > 0u) v = sample_surfaces.last[0];
            merge float4(v + 0.0625, 0.0, 0.0, 1.0) into e.target;
        }

        system paint_trail each fragment px of entity e (in DrawRect d) with TrailPaint {
            float v = 0.0;
            if (frameIndex > 0u) v = sampleSurface(trail.claim(), px.screenUv).r;
            merge float4(v + 0.0625, 0.0, 0.0, 1.0) into e.target;
        }
        """;

    [Test]
    public void ASurfaceAndHistoryRestoreExactBytesOnDeviceFromRamAndAWorldFile()
    {
        const float dt = 1f / 240f;
        SpinePlan plan = SpineBackend.Compile([("accum.xs", AccumSource)]);
        string game = GamePaths.GameFolder;
        string oldUser = GamePaths.UserFolder("xanadu");
        string temp = Path.Combine(Path.GetTempPath(), "xanadu-surface-test-" + Guid.NewGuid().ToString("N"));
        GamePaths.UseRoots(game, temp);
        try
        {
            GpuSpine.Require().Run(device =>
            {
                using var rig = new Rig(device, plan);
                for (uint f = 0; f <= 2; f++)
                    rig.Frame(f, f * dt);
                rig.World.Snapshot(1);
                rig.World.Snapshot(2, spill: true);
                rig.Frame(3, 3 * dt);
                Row row3 = rig.LastRow();
                Assert.That(row3.Z, Is.EqualTo(3u));
                Assert.That(row3.X, Is.GreaterThan(0u), "the multi-frame surface accumulated across frames");
                Assert.That(row3.Y, Is.GreaterThan(0u), "the History surface accumulated across frames");
                rig.World.Snapshot(3, spill: true);
                rig.Frame(4, 4 * dt);
                rig.WaitSpilled(2);
                rig.WaitSpilled(3);
                Assert.That(rig.World.ExportSnapshot(2, out SpineBackup? at2), Is.True);
                Assert.That(rig.World.ExportSnapshot(3, out SpineBackup? at3), Is.True);
                byte[][] reference = SurfaceBytes(at3!);
                Assert.That(reference, Has.Length.EqualTo(3), "acc[0], trail[0] and trail[1] (the History halves)");
                Assert.That(SurfaceBytes(at2!)[0].SequenceEqual(reference[0]), Is.False, "the surface changed from frame 2 to frame 3");

                Assert.That(rig.World.Restore(1), Is.True);
                Assert.That(rig.World.RestoreNote, Is.Null);
                rig.Frame(3, 3 * dt);
                Assert.That(rig.LastRow(), Is.EqualTo(row3), "the device snapshot restored the surfaces the frame reads");
                rig.World.Snapshot(4, spill: true);
                rig.Frame(4, 4 * dt);
                rig.WaitSpilled(4);
                Assert.That(rig.World.ExportSnapshot(4, out SpineBackup? deviceRun), Is.True);
                AssertBytesEqual(SurfaceBytes(deviceRun!), reference, "device snapshot");

                Assert.That(rig.World.Restore(2), Is.True);
                rig.Frame(3, 3 * dt);
                Assert.That(rig.LastRow(), Is.EqualTo(row3), "the RAM snapshot restored the surfaces the frame reads");
                rig.World.Snapshot(5, spill: true);
                rig.Frame(4, 4 * dt);
                rig.WaitSpilled(5);
                Assert.That(rig.World.ExportSnapshot(5, out SpineBackup? ramRun), Is.True);
                AssertBytesEqual(SurfaceBytes(ramRun!), reference, "RAM spill");

                SpineBackup saved = at2! with { Tape = new SpineBackupTape([], true) };
                var store = new WorldBackupStore();
                string backupPath = store.DefaultPath("surface round trip");
                (string? path, string? problem) = store.Save(backupPath, saved);
                Assert.That(problem, Is.Null);
                Assert.That(File.Exists(path), Is.True);
                SpineBackup? loaded = store.Load(path!, out problem);
                Assert.That(problem, Is.Null);
                Assert.That(loaded, Is.Not.Null);
                Assert.That(loaded!.Histories, Has.Count.EqualTo(1));
                Assert.That(loaded.Histories[0].Pool, Is.EqualTo("trail"));

                using var fresh = new Rig(device, plan);
                Assert.That(fresh.World.ImportSnapshot(1, loaded), Is.True);
                Assert.That(fresh.World.Restore(1), Is.True);
                Assert.That(fresh.World.RestoreNote, Is.Null);
                fresh.Frame(3, 3 * dt);
                Assert.That(fresh.LastRow(), Is.EqualTo(row3), "the world file restored the surfaces the frame reads");
                fresh.World.Snapshot(4, spill: true);
                fresh.Frame(4, 4 * dt);
                fresh.WaitSpilled(4);
                Assert.That(fresh.World.ExportSnapshot(4, out SpineBackup? fileRun), Is.True);
                AssertBytesEqual(SurfaceBytes(fileRun!), reference, "world file");
                return 0;
            });
        }
        finally
        {
            GamePaths.UseRoots(game, oldUser);
            try { Directory.Delete(temp, recursive: true); } catch (IOException) { }
        }
    }

    private const string ChangedFormatSource = """
        pool Surface acc[1] { format: rgba16f, size: (4, 4), life: multi_frame };
        pool Surface trail[1] { format: rgba8, size: (4, 4), life: multi_frame, history: true };
        public tag AccPaint;
        public tag TrailPaint;
        outbox uint4 seen[1];

        system sample_surfaces each i < 1 {
            list float last[2];
            float a = 0.0;
            float h = 0.0;
            if (frameIndex > 0u) {
                a = sampleSurface(acc.claim(), float2(0.5, 0.5)).r;
                h = sampleSurface(trail.claim(), float2(0.5, 0.5)).r;
            }
            last[0] = a;
            last[1] = h;
            seen[0] = uint4(uint(a * 255.0 + 0.5), uint(h * 255.0 + 0.5), frameIndex, 0u);
        }

        system setup once {
            list uint state[1];
            if (state[0] != 0u) return;
            let a = spawn;
            add AccPaint to a;
            add DrawRect(rect: float4(0.0, 0.0, 4.0, 4.0)) to a;
            add Target(acc.claim()) to a;
            let t = spawn;
            add TrailPaint to t;
            add DrawRect(rect: float4(0.0, 0.0, 4.0, 4.0)) to t;
            add Target(trail.claim()) to t;
            state[0] = 1u;
        }

        system paint_acc each fragment px of entity e (in DrawRect d) with AccPaint {
            float v = 0.0;
            if (frameIndex > 0u) v = sample_surfaces.last[0];
            merge float4(v + 0.0625, 0.0, 0.0, 1.0) into e.target;
        }

        system paint_trail each fragment px of entity e (in DrawRect d) with TrailPaint {
            float v = 0.0;
            if (frameIndex > 0u) v = sampleSurface(trail.claim(), px.screenUv).r;
            merge float4(v + 0.0625, 0.0, 0.0, 1.0) into e.target;
        }
        """;

    [Test]
    public void AChangedSurfaceFormatStartsClearWhileMatchingSurfacesRestore()
    {
        const float dt = 1f / 240f;
        SpinePlan plan = SpineBackend.Compile([("accum.xs", AccumSource)]);
        SpinePlan changed = SpineBackend.Compile([("accum.xs", ChangedFormatSource)]);
        GpuSpine.Require().Run(device =>
        {
            using var rig = new Rig(device, plan);
            for (uint f = 0; f <= 2; f++)
                rig.Frame(f, f * dt);
            rig.World.Snapshot(1, spill: true);
            rig.Frame(3, 3 * dt);
            rig.WaitSpilled(1);
            Assert.That(rig.World.ExportSnapshot(1, out SpineBackup? saved), Is.True);
            Row row3 = rig.LastRow();

            using var other = new Rig(device, plan);
            other.Frame(0, 0f);
            other.World.Load(changed, keep: true);
            Assert.That(other.World.Kept, Does.Contain("surfaces started clear: acc"));
            Assert.That(other.World.Kept, Does.Not.Contain("trail"));

            using var changedRig = new Rig(device, changed);
            Assert.That(changedRig.World.ImportSnapshot(1, saved!), Is.True);
            Assert.That(changedRig.World.Restore(1), Is.True);
            Assert.That(changedRig.World.RestoreNote, Is.EqualTo("surfaces started clear: acc"));
            changedRig.Frame(3, 3 * dt);
            Row after = changedRig.LastRow();
            Assert.That(after.Y, Is.EqualTo(row3.Y), "trail kept by name and format continued from its restored History");
            Assert.That(after.X, Is.EqualTo(0u), "acc changed format, so it started clear");
            return 0;
        });
    }

    private const string ScreenSource = """
        pool Surface screenAcc[1] { format: rgba8, size: screen, life: multi_frame };
        public tag ScreenPaint;
        outbox uint4 seen[1];

        system sample_screen each i < 1 {
            list float last[1];
            float v = 0.0;
            if (frameIndex > 0u) v = sampleSurface(screenAcc.claim(), float2(0.5, 0.5)).r;
            last[0] = v;
            seen[0] = uint4(uint(v * 255.0 + 0.5), frameIndex, 0u, 0u);
        }

        system setup once {
            list uint state[1];
            if (state[0] != 0u) return;
            let s = spawn;
            add ScreenPaint to s;
            add DrawRect(rect: float4(0.0, 0.0, 64.0, 64.0)) to s;
            add Target(screenAcc.claim()) to s;
            state[0] = 1u;
        }

        system paint_screen each fragment px of entity e (in DrawRect d) with ScreenPaint {
            float v = 0.0;
            if (frameIndex > 0u) v = sample_screen.last[0];
            merge float4(v + 0.0625, 0.0, 0.0, 1.0) into e.target;
        }
        """;

    [Test]
    public void AScreenSizedSurfaceRestoredAtAnotherSizeIsReportedClear()
    {
        const float dt = 1f / 240f;
        SpinePlan plan = SpineBackend.Compile([("screen.xs", ScreenSource)]);
        GpuSpine.Require().Run(device =>
        {
            using var rig = new Rig(device, plan);
            for (uint f = 0; f <= 2; f++)
                rig.Frame(f, f * dt);
            rig.World.Snapshot(1, spill: true);
            rig.Frame(3, 3 * dt);
            rig.WaitSpilled(1);
            Assert.That(rig.World.ExportSnapshot(1, out SpineBackup? saved), Is.True);
            Assert.That(rig.LastRow().X, Is.GreaterThan(0u), "the screen-sized surface accumulated before the snapshot");

            using var other = new Rig(device, plan, 32);
            other.Frame(0, 0f);
            Assert.That(other.World.ImportSnapshot(1, saved!), Is.True);
            Assert.That(other.World.Restore(1), Is.True);
            Assert.That(other.World.RestoreNote, Is.EqualTo("surfaces started clear: screenAcc"));
            other.Frame(3, 3 * dt);
            Assert.That(other.LastRow().X, Is.EqualTo(0u), "the surface cleared at the new screen size");

            using var same = new Rig(device, plan);
            Assert.That(same.World.ImportSnapshot(1, saved!), Is.True);
            Assert.That(same.World.Restore(1), Is.True);
            Assert.That(same.World.RestoreNote, Is.Null, "the same size restores the surface");
            return 0;
        });
    }

    private static byte[][] SurfaceBytes(SpineBackup backup) =>
        [.. backup.Sections.Where(s => s.Part == SpineBackupPart.Surface).Select(s => s.Bytes)];

    private static void AssertBytesEqual(byte[][] actual, byte[][] expected, string what)
    {
        Assert.That(actual, Has.Length.EqualTo(expected.Length), $"{what}: surface section count");
        for (int i = 0; i < expected.Length; i++)
            Assert.That(actual[i].SequenceEqual(expected[i]), Is.True, $"{what}: surface section {i} differs");
    }

    /// <summary>One world, target, frame counter and the snapshot it last spilled (for the changed-plan test).</summary>
    private sealed class Rig : IDisposable
    {
        private readonly GraphicsDevice _device;
        private readonly Texture _target;
        private long _run;

        public Rig(GraphicsDevice device, SpinePlan plan, uint size = 64)
        {
            _device = device;
            World = SpineWorlds.Create(device);
            World.Load(plan);
            World.Bridge.ReadOutbox(Seen);
            _target = Texture.Create2D(device, "spine:surface-target", size, size, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
        }

        public ISpineWorld World { get; }

        public void Frame(uint frame, float time)
        {
            CommandBuffer commands = _device.AcquireCommandBuffer();
            World.RunFrame(commands, _target, _run, _run - 1, new SpineClock(frame, time, 1f / 240f, 0f));
            Fence fence = _device.SubmitAndAcquireFence(commands);
            _device.WaitForFence(fence);
            _run++;
            World.Listen(_run - 1);
        }

        public Row LastRow() => World.Bridge.ReadOutbox(Seen).ToArray()[0];

        public SpineSnapshotInfo WaitSpilled(int slot)
        {
            for (int i = 0; i < 10_000; i++)
            {
                if (World.SnapshotInfo(slot) is { InRam: true } info)
                    return info;
                World.Listen(_run - 1);
                Thread.Sleep(1);
            }
            Assert.Fail($"snapshot {slot} never reached RAM");
            return default;
        }

        public void Dispose()
        {
            World.Dispose();
            _target.Dispose();
        }
    }
}
