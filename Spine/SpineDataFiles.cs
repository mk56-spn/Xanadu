using System;
using System.Collections.Generic;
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

    /// <summary>
/// Fills each of the plan's file-backed buffers from its file (one with no file yet starts zeroed), and each
/// <c>bytes:</c> buffer with its asset's raw bytes (a missing asset fails the load).
/// </summary>
    public void Load(SpinePlan plan, IGpuBridge bridge)
    {
        foreach (SpineBufferSlot slot in _waiting)
            _saved.Add(new SpineBufferSave(slot.Name, slot.File!, 0, "a new plan was loaded before the GPU sent it back"));
        _waiting.Clear();

        if (ShaderData.Store is not { } store)
            return;
        foreach (SpineBufferSlot slot in plan.Buffers)
        {
            if (slot.Asset is { } asset)
            {
                byte[] bytes = store.ReadAsset(asset)
                    ?? throw new InvalidOperationException($"pool Buffer {slot.Name} reads bytes: \"{asset}\", which isn't under Assets/");
                bridge.SetBuffer(slot.Name, ShaderData.AssetWords(slot.Name, asset, bytes, slot.Bytes));
                continue;
            }
            if (slot.File is not { } file || store.Read(file) is not { } rows)
                continue;
            if (rows.Type != slot.Type || rows.Stride != slot.Stride)
                throw new InvalidOperationException(
                    $"shader data {file} holds {rows.Type} rows of {rows.Stride} bytes; pool Buffer {slot.Name} reads {slot.Type} rows of {slot.Stride}");
            long holds = (long)slot.Count * slot.Rows;
            if (rows.Rows > holds)
                throw new InvalidOperationException($"shader data {file} has {rows.Rows} rows; pool Buffer {slot.Name} holds {holds}");
            bridge.SetBuffer(slot.Name, rows.Bytes);
        }
    }

    /// <summary>Asks the GPU for each file-backed buffer; how many will be saved.</summary>
    public int Save(SpinePlan? plan, IGpuBridge bridge)
    {
        if (plan is null)
            return 0;
        int asked = 0;
        foreach (SpineBufferSlot slot in plan.Buffers)
        {
            if (slot.File is null || _waiting.Contains(slot))
                continue;
            bridge.AskBuffer(slot.Name);
            _waiting.Add(slot);
            asked++;
        }
        return asked;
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
