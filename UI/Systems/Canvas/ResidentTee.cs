using System;
using System.Numerics;

namespace Xanadu.Ui.Systems.Canvas;

/// <summary>
/// One mount's tree kept twice (Docs/xslang/spine.md §8.6 stage 1): every write goes to <paramref name="reads"/>, the
/// host's tree, and to <paramref name="spine"/>, the same rows in the GPU world. Hits, laid boxes and pointers come
/// from <paramref name="reads"/> alone, so the UI behaves as it does on the host's tree; both lay out the same rows,
/// and the host draws those under the stage line while the Spine draws the rest.
/// </summary>
public sealed class ResidentTee(IResidentTree reads, SpineResidentTree spine) : IResidentTree
{
    public IResidentTree Reads => reads;

    public SpineResidentTree Spine => spine;

    public int Add(Handle item)
    {
        int slot = reads.Add(item);
        spine.AddAt(slot, item);
        return slot;
    }

    public void Remove(int slot)
    {
        reads.Remove(slot);
        spine.Remove(slot);
    }

    public void SetParent(int slot, int parent)
    {
        reads.SetParent(slot, parent);
        spine.SetParent(slot, parent);
    }

    public void SetPaint(int slot, in ResidentPaint paint)
    {
        reads.SetPaint(slot, paint);
        spine.SetPaint(slot, paint);
    }

    public ResidentColumn<T> Column<T>(string name, T rest) where T : unmanaged
    {
        ResidentColumn<T> column = reads.Column(name, rest);
        spine.Watch(column);
        return column;
    }

    public void SetOrder(ReadOnlySpan<int> slots, ReadOnlySpan<int> z)
    {
        reads.SetOrder(slots, z);
        spine.SetOrder(slots, z);
    }

    public Vector2 Pointer
    {
        set
        {
            reads.Pointer = value;
            spine.Pointer = value;
        }
    }

    public uint Presses
    {
        set
        {
            reads.Presses = value;
            spine.Presses = value;
        }
    }

    public ResidentHit Hit => reads.Hit;

    public long Frame => reads.Frame;

    public long LaidFrame => reads.LaidFrame;

    public bool TryLaid(int slot, out Vector4 box, out Vector2 position) => reads.TryLaid(slot, out box, out position);

    public bool TryPointed(int slot, out ResidentPointer pointer, out Vector2 tested) => reads.TryPointed(slot, out pointer, out tested);
}
