using System;
using System.Collections.Generic;
using System.Linq;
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
        bridge.SetBuffer(slot.Name, bytes);
        _filled.Add(slot.Name);
        _fills[slot.Name] = _fills.GetValueOrDefault(slot.Name) + 1;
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
        if (rows.Type != slot.Type || rows.Stride != slot.Stride)
            throw new InvalidOperationException(
                $"shader data {file} holds {rows.Type} rows of {rows.Stride} bytes; pool Buffer {slot.Name} reads {slot.Type} rows of {slot.Stride}");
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
            if (bridge.TakeBuffer(slot.Name) is not { } bytes)
                continue;
            _waiting.RemoveAt(i);
            int rows = slot.Count * slot.Rows;
            byte[] used = bytes.Length > rows * slot.Stride ? bytes[..(rows * slot.Stride)] : bytes;
            string? problem = ShaderData.Store is { } store
                ? store.Write(slot.File!, new ShaderDataRows(slot.Type, slot.Stride, used))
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
