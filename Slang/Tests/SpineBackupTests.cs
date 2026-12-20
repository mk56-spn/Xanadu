using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Serialisation.Spine;
using Xanadu.Spine;
using Xanadu.Slang.Spine;
using Xanadu.Storage.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Snapshots spilled to host RAM, restored from RAM, carried into recompiled code and written to and read from disk
/// (Docs/engine.md step 6): minimal inline snippets run on the real device.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineBackupTests
{
    private readonly record struct Row(uint X, uint Y, uint Z, uint W);

    private static readonly OutboxId<Row> Seen = new("seen");

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string CounterSource = """
        component Counter { uint n; float4 v; }
        outbox uint4 seen[1];
        system setup once {
            list uint made[1];
            if (made[0] != 0u) return;
            let e = spawn;
            add Counter(n: 1u, v: float4(1.0, 2.0, 3.0, 4.0)) to e;
            made[0] = e.id + 1u;
        }
        system bump after setup each entity e (inout Counter c) {
            c.n += 1u;
            c.v.x += 1.0;
        }
        system report after bump each i < 1 {
            if (setup.made[0] == 0u) return;
            Entity e = entityOf(setup.made[0] - 1u);
            Counter c = get<Counter>(e);
            seen[0] = uint4(c.n, uint(c.v.x), uint(c.v.y), uint(c.v.z));
        }
        """;

    [Test]
    public void ASnapshotSpilledToRamRestoresByteIdentical()
    {
        SpinePlan plan = SpineBackend.Compile([("backup.xs", CounterSource)]);
        GpuSpine.Require().Run(device =>
        {
            using var rig = new Rig(device, plan);
            const float dt = 1f / 240f;
            for (uint f = 0; f < 5; f++)
                rig.Frame(f, f * dt);
            rig.World.Snapshot(1, spill: true);
            rig.Frame(5, 5 * dt);
            rig.World.Snapshot(2, spill: true);
            rig.Frame(6, 6 * dt);
            SpineSnapshotInfo first = rig.WaitSpilled(1);
            SpineSnapshotInfo second = rig.WaitSpilled(2);
            Assert.That(first.InRam, Is.True);
            Assert.That(first.Bytes, Is.LessThan(first.RawBytes), "worlds compress; the RAM copy is smaller than the raw buffers");
            for (uint f = 7; f <= 10; f++)
                rig.Frame(f, f * dt);
            Assert.That(rig.World.ExportSnapshot(2, out SpineBackup? expected), Is.True);
            Assert.That(rig.World.Restore(1), Is.True);
            rig.Frame(5, 5 * dt);
            rig.World.Snapshot(3, spill: true);
            rig.Frame(6, 6 * dt);
            SpineSnapshotInfo third = rig.WaitSpilled(3);
            Assert.That(rig.World.ExportSnapshot(3, out SpineBackup? restored), Is.True);
            Assert.That(third.Clock, Is.EqualTo(second.Clock), "the snapshot kept the clock");
            Assert.That(restored!.PlanId, Is.EqualTo(expected!.PlanId));
            Assert.That(restored.Sections, Has.Count.EqualTo(expected.Sections.Count));
            for (int i = 0; i < expected.Sections.Count; i++)
            {
                SpineBackupSection a = expected.Sections[i], b = restored.Sections[i];
                Assert.That((b.Part, b.Index, b.Name), Is.EqualTo((a.Part, a.Index, a.Name)));
                Assert.That(b.Bytes.SequenceEqual(a.Bytes), Is.True, $"section {a.Part} {a.Name} differs after restoring from RAM");
            }
            return 0;
        });
    }

    private const string CarryA = """
        component Alpha { float x; float y; }
        tag Marked;
        outbox uint4 seen[2];
        system setup once {
            list uint made[1];
            if (made[0] != 0u) return;
            let e = spawn;
            add Alpha(x: 2.0, y: 7.0) to e;
            add Marked to e;
            made[0] = e.id + 1u;
        }
        system bump after setup each entity e (inout Alpha a) {
            if (frameIndex == 1u) { a.x += 1.0; a.y += 2.0; }
        }
        system report after bump each i < 1 {
            if (setup.made[0] == 0u) return;
            Entity e = entityOf(setup.made[0] - 1u);
            seen[1] = uint4(e.id, 0u, 0u, 0u);
        }
        """;

    private const string CarryB = """
        component Alpha { float y; float z = 5.0; }
        component Extra { uint w; }
        tag Marked;
        outbox uint4 seen[2];
        system setup once {
            list uint made[1];
            if (made[0] != 0u) return;
            let e = spawn;
            add Alpha(y: -1.0, z: -1.0) to e;
            made[0] = e.id + 1u;
        }
        system report after setup each i < 1 {
            if (setup.made[0] == 0u) return;
            Entity e = entityOf(setup.made[0] - 1u);
            Alpha a = get<Alpha>(e);
            seen[0] = uint4(uint(a.y * 10.0 + 0.5), uint(a.z * 10.0 + 0.5),
                has<Marked>(e) ? 1u : 0u, has<Extra>(e) ? 1u : 0u);
            seen[1] = uint4(e.id, entityCount, 0u, 0u);
        }
        """;

    [Test]
    public void ARamSnapshotRestoresIntoRecompiledCodeByName()
    {
        SpinePlan planA = SpineBackend.Compile([("a.xs", CarryA)]);
        SpinePlan planB = SpineBackend.Compile([("b.xs", CarryB)]);
        GpuSpine.Require().Run(device =>
        {
            using var rig = new Rig(device, planA);
            const float dt = 1f / 240f;
            rig.Frame(0, 0f);
            rig.Frame(1, dt);
            Row before = rig.World.Bridge.ReadOutbox(Seen).ToArray()[1];
            rig.World.Snapshot(1, spill: true);
            rig.Frame(2, 2 * dt);
            rig.WaitSpilled(1);
            rig.World.Load(planB);
            Assert.That(rig.World.Restore(1), Is.True);
            rig.Frame(2, 2 * dt);
            Row[] rows = rig.World.Bridge.ReadOutbox(Seen).ToArray();
            Assert.That(rows, Is.Not.Empty);
            Assert.That(rows[0], Is.EqualTo(new Row(90u, 50u, 1u, 0u)),
                "y carried by name, new z took its default, the tag stayed, the dropped/extra kind is absent");
            Assert.That(rows[1].X, Is.EqualTo(before.X), "the entity kept its id through the carry");
            Assert.That(rows[1].Y, Is.EqualTo(32769u), "the carried list kept its guard row, so setup did not spawn again");
            return 0;
        });
    }

    private const string SaveSource = """
        component Play { float score; }
        tag Alive;
        relation Buff[4] by kind { uint kind; float left; }
        pool Buffer scores[2] { type: float, rows: 4 };
        outbox uint4 seen[2];
        system setup once {
            list uint made[1];
            if (made[0] != 0u) return;
            let e = spawn;
            add Play(score: 3.5) to e;
            add Alive to e;
            add Buff(kind: 1u, left: 2.5) to e;
            made[0] = e.id + 1u;
            scores[0] = 4.25;
        }
        system report after setup each i < 1 {
            if (setup.made[0] == 0u) return;
            Entity e = entityOf(setup.made[0] - 1u);
            seen[0] = uint4(uint(get<Play>(e).score * 10.0 + 0.5), has<Buff>(e, 1u) ? 1u : 0u,
                uint(get<Buff>(e, 1u).left * 10.0 + 0.5), uint(scores[0] * 100.0 + 0.5));
            seen[1] = uint4(e.id, entityCount, 0u, 0u);
        }
        """;

    private const string ChangedSource = """
        component Play { float score; float bonus = 2.0; }
        tag Alive;
        relation Buff[4] by kind { uint kind; float left; }
        pool Buffer scores[2] { type: float, rows: 4 };
        outbox uint4 seen[2];
        system setup once {
            list uint made[1];
            if (made[0] != 0u) return;
            let e = spawn;
            add Play(score: -1.0, bonus: -1.0) to e;
            made[0] = e.id + 1u;
        }
        system report after setup each i < 1 {
            if (setup.made[0] == 0u) return;
            Entity e = entityOf(setup.made[0] - 1u);
            Play p = get<Play>(e);
            seen[0] = uint4(uint(p.score * 10.0 + 0.5), uint(p.bonus * 10.0 + 0.5),
                has<Alive>(e) ? 1u : 0u, has<Buff>(e, 1u) ? 1u : 0u);
            seen[1] = uint4(uint(scores[0] * 100.0 + 0.5), entityCount, 0u, 0u);
        }
        """;

    [Test]
    public void AWorldBackupRoundTripsThroughDiskAndCarriesByName()
    {
        SpinePlan plan = SpineBackend.Compile([("save.xs", SaveSource)]);
        SpinePlan changed = SpineBackend.Compile([("changed.xs", ChangedSource)]);
        string game = GamePaths.GameFolder;
        string oldUser = GamePaths.UserFolder("xanadu");
        string temp = Path.Combine(Path.GetTempPath(), "xanadu-world-test-" + Guid.NewGuid().ToString("N"));
        GamePaths.UseRoots(game, temp);
        try
        {
            GpuSpine.Require().Run(device =>
            {
                const float dt = 1f / 240f;
                using var rig = new Rig(device, plan);
                rig.Frame(0, 0f);
                rig.Frame(1, dt);
                Row[] savedRows = rig.World.Bridge.ReadOutbox(Seen).ToArray();
                Row saved = savedRows[0];
                Assert.That(saved, Is.EqualTo(new Row(35u, 1u, 25u, 425u)));
                rig.World.Snapshot(1, spill: true);
                rig.Frame(2, 2 * dt);
                rig.WaitSpilled(1);
                Assert.That(rig.World.ExportSnapshot(1, out SpineBackup? exported), Is.True);
                var tape = new SpineBackupTape(
                [
                    new SpineBackupFrame(
                        new SpineBackupInput([3u, 7u], new SpineBackupPointer(new Vector2(12.5f, 34.5f), 2u, -3),
                            [new SpineBackupGamepad(new Vector4(1f, 2f, 3f, 4f), new Vector2(0.5f, -0.5f), 1u, 0u)],
                            [new SpineBackupPress(44u, 0.003f)],
                            new SpineBackupMusic(9.75f, 1u, 4u), [104u, 0x1F600u]),
                        1.25f, 1f / 240f, 0.5f,
                        [SpineEdit.Move(6u, "Play", "score", new Vector4(1f, 2f, 3f, 4f), group: 9u), SpineEdit.Reparent(6u, 2u, 1u)],
                        [new SpineBackupTune("speed", new Vector4(5f, 6f, 7f, 8f))]),
                ], false);
                SpineBackup backup = exported! with { Tape = tape };
                var store = new WorldBackupStore();
                string defaultPath = store.DefaultPath("round trip");
                (string? path, string? problem) = store.Save(defaultPath, backup);
                Assert.That(problem, Is.Null);
                Assert.That(File.Exists(path), Is.True, $"no file at {path}");
                SpineBackup? loaded = store.Load(path!, out problem);
                Assert.That(problem, Is.Null);
                Assert.That(loaded, Is.Not.Null);
                Assert.That(loaded!.Tape.FromStart, Is.False);
                Assert.That(loaded.Tape.Frames, Has.Count.EqualTo(1));
                SpineBackupFrame tf = loaded.Tape.Frames[0];
                Assert.That(tf.Time, Is.EqualTo(1.25f));
                Assert.That(tf.Dt, Is.EqualTo(1f / 240f));
                Assert.That(tf.Beat, Is.EqualTo(0.5f));
                Assert.That(tf.Input.Keys, Is.EqualTo(new uint[] { 3u, 7u }));
                Assert.That(tf.Input.Pointer, Is.EqualTo(new SpineBackupPointer(new Vector2(12.5f, 34.5f), 2u, -3)));
                Assert.That(tf.Input.Pads[0], Is.EqualTo(new SpineBackupGamepad(new Vector4(1f, 2f, 3f, 4f), new Vector2(0.5f, -0.5f), 1u, 0u)));
                Assert.That(tf.Input.Presses, Is.EqualTo(new[] { new SpineBackupPress(44u, 0.003f) }));
                Assert.That(tf.Input.Music, Is.EqualTo(new SpineBackupMusic(9.75f, 1u, 4u)));
                Assert.That(tf.Input.Text, Is.EqualTo(new uint[] { 104u, 0x1F600u }));
                Assert.That(tf.Edits, Is.EqualTo(new[] { SpineEdit.Move(6u, "Play", "score", new Vector4(1f, 2f, 3f, 4f), group: 9u), SpineEdit.Reparent(6u, 2u, 1u) }));
                Assert.That(tf.Tunes[0], Is.EqualTo(new SpineBackupTune("speed", new Vector4(5f, 6f, 7f, 8f))));
                Assert.That(loaded.PlanId, Is.EqualTo(backup.PlanId));
                Assert.That(loaded.Clock, Is.EqualTo(backup.Clock));
                Assert.That(loaded.Sections, Has.Count.EqualTo(backup.Sections.Count));
                for (int i = 0; i < backup.Sections.Count; i++)
                    Assert.That(loaded.Sections[i].Bytes.SequenceEqual(backup.Sections[i].Bytes), Is.True, $"section {i} differs after disk");

                using var fresh = new Rig(device, plan);
                Assert.That(fresh.World.ImportSnapshot(1, loaded), Is.True);
                Assert.That(fresh.World.Restore(1), Is.True);
                fresh.Frame(2, 2 * dt);
                Row[] same = fresh.World.Bridge.ReadOutbox(Seen).ToArray();
                Assert.That(same[0], Is.EqualTo(new Row(35u, 1u, 25u, 425u)), "the world read back from disk holds its component, tag, relation and pool");
                Assert.That(same[1].X, Is.EqualTo(savedRows[1].X), "the entity kept its id");

                using var changedRig = new Rig(device, changed);
                Assert.That(changedRig.World.ImportSnapshot(1, loaded), Is.True);
                Assert.That(changedRig.World.Restore(1), Is.True);
                changedRig.Frame(2, 2 * dt);
                Row[] carried = changedRig.World.Bridge.ReadOutbox(Seen).ToArray();
                Assert.That(carried[0], Is.EqualTo(new Row(35u, 20u, 1u, 0u)),
                    "a world from disk carries by name into changed code: score kept, bonus defaulted, tag kept, relations start empty");
                Assert.That(carried[1], Is.EqualTo(new Row(425u, 32769u, 0u, 0u)), "its pool Buffer carried and its list kept setup from spawning again");
                return 0;
            });
        }
        finally
        {
            GamePaths.UseRoots(game, oldUser);
            try { Directory.Delete(temp, recursive: true); } catch (IOException) { }
        }
    }

    [Test]
    public void AWorldFileRejectsAnotherVersionAndATruncatedTape()
    {
        var frame = new SpineBackupFrame(
            new SpineBackupInput([1u], new SpineBackupPointer(new Vector2(1f, 2f), 0u, 0), [], [], new SpineBackupMusic(0f, 0u, 0u), []),
            1f, 1f / 240f, 0f, [], []);
        var layout = new SpineBackupLayout(0, 0, 0, 0, 0, 0, 0, 4, 0, [], [], [], [], [], [], []);
        var backup = new SpineBackup("plan", layout, new SpineBackupClock(0, 0f, 0f, 0f), 0, [], [],
            new SpineBackupTape([frame], true), [], [], []);
        byte[] bytes = WorldBackupFile.Write(backup);
        Assert.That(System.Text.Encoding.ASCII.GetString(bytes, 0, 4), Is.EqualTo("XWB7"));
        Assert.That(WorldBackupFile.Read(bytes).Tape.Frames, Has.Count.EqualTo(1));
        byte[] old = [.. bytes];
        "XWB1"u8.CopyTo(old);
        Assert.Throws<InvalidDataException>(() => WorldBackupFile.Read(old), "an old version is refused");
        Assert.Throws<InvalidDataException>(() => WorldBackupFile.Read(bytes[..^3]), "a truncated file is refused");
    }

    /// <summary>One world, target and frame counter for the backup tests.</summary>
    private sealed class Rig : IDisposable
    {
        private readonly GraphicsDevice _device;
        private readonly Texture _target;
        private long _run;

        public Rig(GraphicsDevice device, SpinePlan plan)
        {
            _device = device;
            World = SpineWorlds.Create(device);
            World.Load(plan);
            World.Bridge.ReadOutbox(Seen);
            _target = Texture.Create2D(device, "spine:backup-target", 64, 64, TextureFormat.R8G8B8A8Unorm,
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
