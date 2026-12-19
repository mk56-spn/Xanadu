using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// A plan's relation types (Docs/xslang/spine.md §9.4f): each one's rows (a count word, then its capacity of rows sorted
/// by owner and key), its spare rows and its playback work, at the plan's BDA slots. The world's init pass empties them
/// and only the GPU writes them after; a snapshot or a carry copies the rows (<see cref="Rows"/>), the rest is scratch.
/// </summary>
internal sealed class SpineRelationPools : IDisposable
{
    private readonly IReadOnlyList<SpineRelationSlot> _slots;
    private readonly Buffer[] _rows, _spare, _work;

    public SpineRelationPools(GraphicsDevice device, SpinePlan plan, SpineUploads uploads)
    {
        _slots = plan.Relations;
        (_rows, _spare, _work) = (new Buffer[_slots.Count], new Buffer[_slots.Count], new Buffer[_slots.Count]);
        for (int i = 0; i < _slots.Count; i++)
        {
            _rows[i] = Create(device, uploads, $"relation {_slots[i].Name} rows", _slots[i].RowsBytes);
            _spare[i] = Create(device, uploads, $"relation {_slots[i].Name} spare rows", _slots[i].SpareBytes);
            _work[i] = Create(device, uploads, $"relation {_slots[i].Name} work", _slots[i].WorkBytes);
        }
    }

    /// <summary>The rows of the relation type <paramref name="name"/>, count word first; null when the plan has none.</summary>
    public Buffer? Rows(string name)
    {
        for (int i = 0; i < _slots.Count; i++)
            if (_slots[i].Name == name)
                return _rows[i];
        return null;
    }

    /// <summary>Lets DATA ask each type's rows back by its name (<see cref="SpineRows.RelationRows"/>), count word first.</summary>
    public void Readable(SpineBuffers buffers)
    {
        for (int i = 0; i < _slots.Count; i++)
            buffers.Readable(SpineRows.RelationRows(_slots[i].Name), (_rows[i], (uint)_rows[i].Size));
    }

    /// <summary>Each type's rows, spare rows and work at their plan slots in the BDA table.</summary>
    public void Addresses(Action<int, Buffer> set)
    {
        for (int i = 0; i < _slots.Count; i++)
        {
            set(_slots[i].RowsBdaSlot, _rows[i]);
            set(_slots[i].SpareBdaSlot, _spare[i]);
            set(_slots[i].WorkBdaSlot, _work[i]);
        }
    }

    private static Buffer Create(GraphicsDevice device, SpineUploads uploads, string what, long bytes)
    {
        Buffer buffer = SpineAlloc.Buffer(device, $"spine:{what}", what, checked((uint)Math.Max(16L, bytes)),
            BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite | BufferUsageFlags.GraphicsStorageRead);
        uploads.Touch(buffer);
        return buffer;
    }

    public void Dispose()
    {
        foreach (Buffer b in _rows) b.Dispose();
        foreach (Buffer b in _spare) b.Dispose();
        foreach (Buffer b in _work) b.Dispose();
    }
}
