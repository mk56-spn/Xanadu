using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;

namespace Xanadu.Spine;

/// <summary>
/// The host's snapshot slots (Docs/xslang/spine.md §12.3, Docs/engine.md step 6): each holds a device snapshot, or an
/// in-RAM image after an asynchronous readback freed its device buffers. The RAM budget is the caller's; this class
/// never blocks a frame on a fence, maps a finished readback in <see cref="Listen"/>, and packs it on a worker thread.
/// </summary>
internal sealed class SpineSnapshots(GraphicsDevice device, SpineRetire retire) : IDisposable
{
    private sealed class Slot
    {
        public SpineSnapshot? Device;
        public SpineSnapshotImage? Image;
        public IReadOnlyDictionary<string, int> Fills = new Dictionary<string, int>();
        public bool SpillWanted;
        public bool Spilling;
    }

    private sealed class SpillJob
    {
        public int Slot;
        public SpineSnapshot Snapshot = null!;
        public SpineSnapshotReadback? Readback;
        public long Frame;
        public Task<SpineSnapshotImage>? Packing;
        public IReadOnlyList<SpineBackupFill> Fills = [];
        public IReadOnlyList<SpineBackupHistory> Histories = [];
    }

    private readonly Dictionary<int, Slot> _slots = new();
    private readonly Dictionary<int, (bool Spill, bool Now)> _requested = new();
    private readonly List<SpillJob> _jobs = [];

    /// <summary>Asks for <paramref name="slot"/> to be taken as the world now stands at the next frame; <paramref name="spill"/> also reads it back into RAM.</summary>
    public void Request(int slot, bool spill, bool now) => _requested[slot] = (spill, now);

    /// <summary>Asks for an existing device snapshot in <paramref name="slot"/> to be read back into RAM at the next frame.</summary>
    public void Spill(int slot)
    {
        if (_requested.TryGetValue(slot, out (bool Spill, bool Now) requested))
            _requested[slot] = (true, requested.Now);
        else if (_slots.TryGetValue(slot, out Slot? held) && held.Device is not null && held.Image is null && !held.Spilling)
            held.SpillWanted = true;
    }

    public void Forget(int slot)
    {
        _requested.Remove(slot);
        if (_slots.Remove(slot, out Slot? gone) && gone.Device is not null && gone.Device.Release())
            retire.Defer(gone.Device);
    }

    public bool Has(int slot) => _slots.TryGetValue(slot, out Slot? held) && (held.Device is not null || held.Image is not null);

    public SpineSnapshotInfo? Info(int slot)
    {
        if (!_slots.TryGetValue(slot, out Slot? held))
            return null;
        if (held.Image is { } image)
            return new SpineSnapshotInfo(true, false, image.Bytes, image.RawBytes, image.Clock);
        if (held.Device is { } device)
            return new SpineSnapshotInfo(false, held.Spilling || held.SpillWanted, 0, device.RawBytes, device.Clock);
        return null;
    }

    public bool TryGet(int slot, out SpineSnapshot? device, out SpineSnapshotImage? image, out IReadOnlyDictionary<string, int> fills)
    {
        if (_slots.TryGetValue(slot, out Slot? held) && (held.Device is not null || held.Image is not null))
        {
            (device, image, fills) = (held.Device, held.Image, held.Fills);
            return true;
        }
        (device, image, fills) = (null, null, new Dictionary<string, int>());
        return false;
    }

    /// <summary>Before a frame's own work: takes every requested snapshot, submitted ahead of the frame, and records the readbacks of snapshots asked to spill.</summary>
    public void Service(SpineRunner runner, CommandBuffer cmd, long run, SpineClock clock, IReadOnlyDictionary<string, int> fills)
    {
        Take(runner, cmd, run, clock, fills, onlyNow: false);
        foreach (KeyValuePair<int, Slot> pair in _slots)
            if (pair.Value.SpillWanted && !pair.Value.Spilling && pair.Value.Device is not null && pair.Value.Image is null)
            {
                pair.Value.SpillWanted = false;
                BeginSpill(pair.Key, pair.Value, cmd, run);
            }
    }

    /// <summary>Before a pending restore applies: takes only "now" snapshots, of the world's buffers as they still stand.</summary>
    public void ServiceNow(SpineRunner runner, CommandBuffer cmd, long run, SpineClock clock, IReadOnlyDictionary<string, int> fills) =>
        Take(runner, cmd, run, clock, fills, onlyNow: true);

    private void Take(SpineRunner runner, CommandBuffer cmd, long run, SpineClock clock, IReadOnlyDictionary<string, int> fills, bool onlyNow)
    {
        if (_requested.Count == 0)
            return;
        IReadOnlyList<int> slots = [.. _requested.Keys];
        IReadOnlyDictionary<string, int> then = new Dictionary<string, int>(fills);
        foreach (int slot in slots)
        {
            (bool spill, bool now) = _requested[slot];
            if (onlyNow && !now)
                continue;
            _requested.Remove(slot);
            Forget(slot);
            // On the queue before anything else is made: SDL submits by itself while it makes a texture, and moves buffers
            // to defragment as it does. A copy still waiting in the frame's own commands would be moved before it ran, empty.
            CommandBuffer copies = device.AcquireCommandBuffer();
            SpineSnapshot snapshot = runner.TakeSnapshot(copies, clock);
            device.Submit(copies);
            var held = new Slot { Device = snapshot, Fills = then, SpillWanted = spill };
            _slots[slot] = held;
            if (spill)
                BeginSpill(slot, held, cmd, run);
        }
    }

    private void BeginSpill(int slot, Slot held, CommandBuffer cmd, long run)
    {
        SpineSnapshot snapshot = held.Device!;
        snapshot.Retain();
        held.Spilling = true;
        held.SpillWanted = false;
        var job = new SpillJob
        {
            Slot = slot,
            Snapshot = snapshot,
            Readback = SpineSnapshotReadback.Record(device, cmd, snapshot),
            Frame = run,
            Fills = [.. held.Fills.Select(f => new SpineBackupFill(f.Key, f.Value))],
            Histories = snapshot.Histories,
        };
        _jobs.Add(job);
    }

    /// <summary>After a frame finished: maps finished readbacks, packs them off thread, and installs finished images into their slots.</summary>
    public void Listen(long finishedRun)
    {
        for (int i = 0; i < _jobs.Count; i++)
        {
            SpillJob job = _jobs[i];
            if (job.Readback is null || job.Frame > finishedRun)
                continue;
            List<(SpineBackupPart Part, int Index, string Name, int Width, int Height, byte[] Bytes)> raw = job.Readback.Read();
            job.Readback = null;
            SpineWorldShape shape = job.Snapshot.Shape;
            SpineClock clock = job.Snapshot.Clock;
            long pool = job.Snapshot.PoolBytes;
            IReadOnlyList<ulong> listAddresses = job.Snapshot.ListAddressList;
            IReadOnlyList<SpineBackupBufferAddress> bufferAddresses = job.Snapshot.BufferAddressList;
            IReadOnlyList<SpineBackupFill> fills = job.Fills;
            IReadOnlyList<SpineBackupHistory> histories = job.Histories;
            if (job.Snapshot.Release())
                retire.Defer(job.Snapshot);
            if (raw.Any(r => r.Part != SpineBackupPart.Surface && r.Bytes.Length % 4 != 0))
            {
                // The upload scatter works in whole words; pad a section whose buffer size was not word-aligned.
                for (int r = 0; r < raw.Count; r++)
                {
                    (SpineBackupPart part, int index, string name, int width, int height, byte[] bytes) = raw[r];
                    if (part == SpineBackupPart.Surface || bytes.Length % 4 == 0)
                        continue;
                    byte[] padded = new byte[(bytes.Length + 3) & ~3];
                    bytes.CopyTo(padded, 0);
                    raw[r] = (part, index, name, width, height, padded);
                }
            }
            job.Packing = Task.Run(() => SpineSnapshotImage.Pack(shape, clock, pool, listAddresses, bufferAddresses, fills, histories, raw));
        }
        for (int i = _jobs.Count - 1; i >= 0; i--)
        {
            SpillJob job = _jobs[i];
            if (job.Readback is not null)
                continue;
            if (job.Packing is not { IsCompleted: true } packing)
                continue;
            _jobs.RemoveAt(i);
            if (packing.IsFaulted)
            {
                Console.Error.WriteLine($"spine: snapshot spill failed: {packing.Exception?.InnerException?.Message}");
                if (_slots.TryGetValue(job.Slot, out Slot? failed) && ReferenceEquals(failed.Device, job.Snapshot))
                    failed.Spilling = false;
                continue;
            }
            if (_slots.TryGetValue(job.Slot, out Slot? held) && ReferenceEquals(held.Device, job.Snapshot))
            {
                held.Image = packing.Result;
                held.Fills = MapFills(packing.Result.Fills);
                held.Spilling = false;
                held.SpillWanted = false;
                if (held.Device is { } gone && gone.Release())
                    retire.Defer(gone);
                held.Device = null;
            }
        }
    }

    /// <summary>The RAM image in <paramref name="slot"/> as a portable backup; false when it is still only on the device.</summary>
    public bool TryExport(int slot, out SpineBackup? backup)
    {
        if (_slots.TryGetValue(slot, out Slot? held) && held.Image is { } image)
        {
            backup = image.ToBackup();
            return true;
        }
        backup = null;
        return false;
    }

    /// <summary>Puts a loaded backup into an in-RAM slot, replacing what was there.</summary>
    public bool Install(int slot, SpineBackup backup, out SpineClock clock)
    {
        Forget(slot);
        SpineSnapshotImage image = SpineSnapshotImage.FromBackup(backup);
        _slots[slot] = new Slot { Image = image, Fills = MapFills(image.Fills), SpillWanted = false, Spilling = false };
        clock = image.Clock;
        return true;
    }

    public void Dispose()
    {
        _requested.Clear();
        foreach (SpillJob job in _jobs)
        {
            job.Readback?.Dispose();
            if (job.Snapshot.Release())
                retire.Defer(job.Snapshot);
        }
        _jobs.Clear();
        foreach (Slot slot in _slots.Values)
            if (slot.Device is not null && slot.Device.Release())
                retire.Defer(slot.Device);
        _slots.Clear();
    }

    private static IReadOnlyDictionary<string, int> MapFills(IReadOnlyList<SpineBackupFill> fills)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (SpineBackupFill fill in fills)
            map[fill.Pool] = fill.Count;
        return map;
    }
}
