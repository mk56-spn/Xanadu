using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// A plan's relation types (Docs/xslang/spine.md §9.4f): each one's rows (a count word, then the rows sorted by owner and
/// key), its spare rows and its playback work, at the plan's BDA slots. The world's init pass empties them and only the
/// GPU writes them after; a snapshot or a carry copies the rows (<see cref="Rows"/>), the rest is scratch. A playback
/// that finds a type hasn't room for its rows and the commands aimed at it waits, and the type grows to what it asked.
/// </summary>
internal sealed class SpineRelationPools : IDisposable
{
    private sealed class Type(SpineRelationSlot slot)
    {
        public readonly SpineRelationSlot Slot = slot;
        public long Capacity;
        public long Wanted = slot.Capacity;
        public Buffer? Rows, Spare, Work;
    }

    private readonly GraphicsDevice _device;
    private readonly SpineUploads _uploads;
    private readonly SpineRetire _retire;
    private readonly Type[] _types;

    public SpineRelationPools(GraphicsDevice device, SpinePlan plan, SpineUploads uploads, SpineRetire retire)
    {
        (_device, _uploads, _retire) = (device, uploads, retire);
        _types = new Type[plan.Relations.Count];
        for (int i = 0; i < _types.Length; i++)
            Make(_types[i] = new Type(plan.Relations[i]));
    }

    /// <summary>The rows of the relation type <paramref name="name"/>, count word first; null when the plan has none.</summary>
    public Buffer? Rows(string name) => Array.Find(_types, t => t.Slot.Name == name)?.Rows;

    /// <summary>Records the type a held playback found too small: its ordinal, and the rows it needs room for.</summary>
    public void MakeRoom(uint errorWord)
    {
        Type type = _types[errorWord >> SpineRelations.ErrorOrdinalShift];
        type.Wanted = Math.Max(type.Wanted, errorWord & SpineRelations.ErrorRequestMask);
        if (type.Wanted > SpineRelations.MaxCapacity)
            throw SpineWorldFullException.Relation(type.Slot.Name, type.Wanted);
    }

    /// <summary>Makes room for every row of another world.</summary>
    public void Fit(ISpineState from)
    {
        foreach (Type type in _types)
            if (from.RelationRows(type.Slot.Name) is { } rows)
                type.Wanted = Math.Max(type.Wanted, Math.Min((rows.Size - SpineRelationSlot.HeadBytes) / type.Slot.RowBytes, SpineRelations.MaxCapacity));
    }

    /// <summary>Makes each type asked for bigger, its rows copied.</summary>
    public void Grow(CommandBuffer cmd, SpineBuffers buffers)
    {
        CopyPass? copy = null;
        foreach (Type type in _types)
        {
            if (type.Wanted <= type.Capacity)
                continue;
            (Buffer rows, Buffer spare, Buffer work) = (type.Rows!, type.Spare!, type.Work!);
            Make(type);
            copy ??= cmd.BeginCopyPass();
            copy.CopyBufferToBuffer(new BufferLocation { Buffer = rows.Handle }, new BufferLocation { Buffer = type.Rows!.Handle }, rows.Size, cycle: false);
            _retire.Defer(rows);
            _retire.Defer(spare);
            _retire.Defer(work);
            Readable(buffers, type);
        }
        if (copy is not null)
            cmd.EndCopyPass(copy);
    }

    /// <summary>Lets DATA ask each type's rows back by its name (<see cref="SpineRows.RelationRows"/>), count word first.</summary>
    public void Readable(SpineBuffers buffers)
    {
        foreach (Type type in _types)
            Readable(buffers, type);
    }

    /// <summary>Each type's rows, spare rows and work at their plan slots in the BDA table.</summary>
    public void Addresses(Action<int, Buffer> set)
    {
        foreach (Type type in _types)
        {
            set(type.Slot.RowsBdaSlot, type.Rows!);
            set(type.Slot.SpareBdaSlot, type.Spare!);
            set(type.Slot.WorkBdaSlot, type.Work!);
        }
    }

    private static void Readable(SpineBuffers buffers, Type type) =>
        buffers.Readable(SpineRows.RelationRows(type.Slot.Name), (type.Rows!, type.Rows!.Size));

    /// <summary>A type's buffers at the size it wants, a power of two (its commands sort in place), which its work tells the shaders.</summary>
    private void Make(Type type)
    {
        SpineRelationSlot slot = type.Slot;
        long capacity = type.Capacity = type.Wanted = SpineGrow.NextPowerOfTwo(type.Wanted);
        type.Rows = Create($"relation {slot.Name} rows", slot.RowsBytes(capacity));
        type.Spare = Create($"relation {slot.Name} spare rows", slot.SpareBytes(capacity));
        type.Work = Create($"relation {slot.Name} work", SpineRelationSlot.WorkBytes(capacity));
        uint word = (uint)capacity;
        _uploads.Add(type.Work, 4 * SpineRelations.CapacityWord, MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref word, 1)));
    }

    private Buffer Create(string what, long bytes)
    {
        bytes = Math.Max(16L, bytes);
        if (bytes > uint.MaxValue)
            throw SpineWorldFullException.TooLarge(what, bytes);
        Buffer buffer = SpineAlloc.Buffer(_device, $"spine:{what}", what, (uint)bytes, SpineGrow.StorageUsage);
        _uploads.Touch(buffer);
        return buffer;
    }

    public void Dispose()
    {
        foreach (Type type in _types)
        {
            type.Rows?.Dispose();
            type.Spare?.Dispose();
            type.Work?.Dispose();
        }
    }
}
