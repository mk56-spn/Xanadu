using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Xanadu.GpuBridge;
using Xanadu.Slang;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>What saving one <c>pool Buffer</c> to its file came to: the rows written, or why it wasn't.</summary>
public sealed record SpineBufferSave(string Pool, string File, int Rows, string? Problem);

/// <summary>
/// A world's <c>pool Buffer … { file: "name" }</c>s and their shader data files (<see cref="ShaderData"/>): each is
/// filled from its file when the plan loads, and asked back from the GPU and written to it on <see cref="Save"/>, all
/// through the bridge. A <c>pool Buffer … { bytes: "path" }</c> is filled with an asset's raw bytes and never saved.
/// A <c>pool List</c>'s file holds its used rows only, one slot after another; a list of more slots starts with each
/// slot's count, padded to whole rows, and says how many slots in its row type (<c>uint[2]</c>).
/// </summary>
internal sealed class SpineDataFiles
{
    private readonly List<SpineBufferSlot> _waiting = [];
    private readonly List<SpineBufferSave> _saved = [];

    /// <summary>What each pool was last filled from: its file and a hash of the bytes.</summary>
    private readonly Dictionary<string, (string Source, string Hash)> _from = new(StringComparer.Ordinal);

    /// <summary>The pools filled since a frame last ran: staged, and not yet in the world.</summary>
    private readonly HashSet<string> _filled = new(StringComparer.Ordinal);

    /// <summary>How many times each pool was filled.</summary>
    private readonly Dictionary<string, int> _fills = new(StringComparer.Ordinal);

    /// <summary>How many times each pool has been filled so far, for a snapshot to keep (<see cref="Refill"/>).</summary>
    public IReadOnlyDictionary<string, int> Fills() => new Dictionary<string, int>(_fills);

    /// <summary>A frame ran: what was staged is in the world now.</summary>
    public void Ran() => _filled.Clear();

    /// <summary>
    /// Fills each of the plan's file-backed buffers from its file (one with no file yet starts zeroed), and each
    /// <c>bytes:</c> buffer with its asset's raw bytes (a missing asset fails the load). With <paramref name="kept"/>, the
    /// plan whose world is carried in, a pool it has too is filled only when its file changed since: the world's rows
    /// are newer than the file they came from. Returns the pools filled, which the carry leaves alone.
    /// </summary>
    public IReadOnlySet<string> Load(SpinePlan plan, IGpuBridge bridge, SpineWorldShape? kept = null)
    {
        foreach (SpineBufferSlot slot in _waiting)
            _saved.Add(new SpineBufferSave(slot.Name, slot.File!, 0, "a new plan was loaded before the GPU sent it back"));
        _waiting.Clear();

        foreach (SpineBufferSlot slot in plan.Buffers)
        {
            if (Read(slot) is not { } bytes)
                continue;
            (string, string) from = (slot.Asset ?? slot.File!, Hash(bytes));
            bool carried = kept?.Buffers.Any(b => b.Name == slot.Name && b.Type == slot.Type && b.Stride == slot.Stride) == true
                && _from.TryGetValue(slot.Name, out (string, string) was) && was == from && !_filled.Contains(slot.Name);
            _from[slot.Name] = from;
            if (!carried)
                Fill(slot, bytes, bridge);
        }
        return new HashSet<string>(_filled);
    }

    /// <summary>
    /// A snapshot is put back that had the fills <paramref name="then"/>: the pools filled since (their file changed) are
    /// filled again, not the snapshot's to bring back. Returns them.
    /// </summary>
    public IReadOnlySet<string> Refill(SpinePlan plan, IGpuBridge bridge, IReadOnlyDictionary<string, int> then)
    {
        foreach (SpineBufferSlot slot in plan.Buffers)
            if (!_filled.Contains(slot.Name) && _fills.GetValueOrDefault(slot.Name) > then.GetValueOrDefault(slot.Name) && Read(slot) is { } bytes)
                Fill(slot, bytes, bridge);
        return new HashSet<string>(_filled);
    }

    private void Fill(SpineBufferSlot slot, byte[] bytes, IGpuBridge bridge)
    {
        if (slot is { CountBuffer: { } count, File: not null })
        {
            uint[] counts = Counts(slot, bytes);
            bridge.SetBuffer(count, MemoryMarshal.AsBytes(counts.AsSpan()));
            bridge.SetBuffer(slot.Name, bytes.AsSpan(HeadBytes(slot)));
        }
        else
            bridge.SetBuffer(slot.Name, bytes);
        _filled.Add(slot.Name);
        _fills[slot.Name] = _fills.GetValueOrDefault(slot.Name) + 1;
    }

    /// <summary>The row type a pool's file names.</summary>
    private static string FileType(SpineBufferSlot slot) => slot.IsList && slot.Count > 1 ? $"{slot.Type}[{slot.Count}]" : slot.Type;

    /// <summary>The bytes of a list's file before its rows: none for one slot, whose count is the rows there are.</summary>
    private static int HeadBytes(SpineBufferSlot slot) => slot.Count > 1 ? (4 * slot.Count + slot.Stride - 1) / slot.Stride * slot.Stride : 0;

    /// <summary>How many rows each slot of a list has in its file's <paramref name="bytes"/>.</summary>
    private static uint[] Counts(SpineBufferSlot slot, byte[] bytes)
    {
        int head = HeadBytes(slot);
        if (head == 0)
            return [(uint)(bytes.Length / slot.Stride)];
        uint[] counts = bytes.Length < head ? [] : MemoryMarshal.Cast<byte, uint>(bytes.AsSpan(0, 4 * slot.Count)).ToArray();
        if (bytes.Length < head || counts.Sum(c => (long)c) * slot.Stride != bytes.Length - head)
            throw new InvalidOperationException($"shader data {slot.File} doesn't hold the rows its counts say, for pool List {slot.Name}");
        return counts;
    }

    /// <summary>A list's file: its counts, then the rows each slot of <paramref name="bytes"/>, the whole buffer, uses.</summary>
    private static (byte[] Bytes, int Rows) Pack(SpineBufferSlot slot, byte[] bytes, byte[] countBytes)
    {
        int holds = SpineBuffers.RowsIn(slot, (uint)bytes.Length), head = HeadBytes(slot);
        uint[] counts = MemoryMarshal.Cast<byte, uint>(countBytes)[..slot.Count].ToArray();
        for (int s = 0; s < counts.Length; s++)
            counts[s] = Math.Min(counts[s], (uint)holds);
        int rows = (int)counts.Sum(c => (long)c);
        byte[] packed = new byte[head + rows * slot.Stride];
        if (head > 0)
            MemoryMarshal.AsBytes(counts.AsSpan()).CopyTo(packed);
        int at = head;
        for (int s = 0; s < counts.Length; s++)
        {
            int size = (int)counts[s] * slot.Stride;
            bytes.AsSpan(s * holds * slot.Stride, size).CopyTo(packed.AsSpan(at));
            at += size;
        }
        return (packed, rows);
    }

    /// <summary>What <paramref name="slot"/>'s file or asset holds now; null for a pool with neither, or no file yet.</summary>
    private static byte[]? Read(SpineBufferSlot slot)
    {
        if (ShaderData.Store is not { } store)
            return null;
        if (slot.Asset is { } asset)
            return ShaderData.AssetWords(slot.Name, asset, store.ReadAsset(asset)
                ?? throw new InvalidOperationException($"pool Buffer {slot.Name} reads bytes: \"{asset}\", which isn't under Assets/"), slot.Bytes);
        if (slot.File is not { } file || store.Read(file) is not { } rows)
            return null;
        if (rows.Type != FileType(slot) || rows.Stride != slot.Stride)
            throw new InvalidOperationException(
                $"shader data {file} holds {rows.Type} rows of {rows.Stride} bytes; pool Buffer {slot.Name} reads {FileType(slot)} rows of {slot.Stride}");
        if (slot.IsList) // It grows to what was saved.
            return rows.Bytes;
        long holds = (long)slot.Count * slot.Rows;
        if (rows.Rows > holds)
            throw new InvalidOperationException($"shader data {file} has {rows.Rows} rows; pool Buffer {slot.Name} holds {holds}");
        return rows.Bytes;
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));

    /// <summary>Asks the GPU for each file-backed buffer; how many will be saved.</summary>
    public int Save(SpinePlan? plan, IGpuBridge bridge)
    {
        if (plan is null)
            return 0;
        int requested = 0;
        foreach (SpineBufferSlot slot in plan.Buffers)
        {
            if (slot.File is null || _waiting.Contains(slot))
                continue;
            bridge.RequestBuffer(slot.Name);
            if (slot.CountBuffer is { } count)
                bridge.RequestBuffer(count);
            _waiting.Add(slot);
            requested++;
        }
        return requested;
    }

    /// <summary>Writes each buffer the GPU has sent back to its file.</summary>
    public void Collect(IGpuBridge bridge)
    {
        for (int i = _waiting.Count - 1; i >= 0; i--)
        {
            SpineBufferSlot slot = _waiting[i];
            // A list's count is asked for with its rows, so once it is here they are, as the same frame left them.
            byte[]? counts = slot.CountBuffer is { } count ? bridge.TakeBuffer(count) : null;
            if (slot.IsList && counts is null || bridge.TakeBuffer(slot.Name) is not { } bytes)
                continue;
            _waiting.RemoveAt(i);
            int rows = slot.Count * slot.Rows;
            byte[] used = bytes.Length > rows * slot.Stride ? bytes[..(rows * slot.Stride)] : bytes;
            if (counts is not null)
                (used, rows) = Pack(slot, bytes, counts);
            string? problem = ShaderData.Store is { } store
                ? store.Write(slot.File!, new ShaderDataRows(FileType(slot), slot.Stride, used))
                : "no shader data store is installed";
            if (problem is null)
                _from[slot.Name] = (slot.File!, Hash(used));
            _saved.Add(new SpineBufferSave(slot.Name, slot.File!, problem is null ? rows : 0, problem));
        }
    }

    /// <summary>The saves finished since the last call.</summary>
    public IReadOnlyList<SpineBufferSave> TakeSaved()
    {
        if (_saved.Count == 0)
            return [];
        SpineBufferSave[] done = [.. _saved];
        _saved.Clear();
        return done;
    }
}
