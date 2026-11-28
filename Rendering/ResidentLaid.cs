using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering;

/// <summary>
/// A tree's rows as layout on the GPU last left them (Assets/Shaders/Engine/canvas/layout.slang): each one's box and place
/// in its parent, and where the pointer was in it (hits.slang <c>pointAt</c>), read back a few frames late from the canvas
/// stack's <c>laidBoxes</c>, <c>laidPositions</c> and <c>pointerIns</c>, with the frame they are about and the pointer
/// tested then. A row given out again since then has no answer.
/// </summary>
internal sealed class ResidentLaid
{
    private Vector4[] _boxes = [];
    private Vector2[] _positions = [];
    private ResidentPointer[] _pointers = [];
    private int _count;

    /// <summary>The pointer the rows' <see cref="ResidentPointer"/>s are about, in the tree's space.</summary>
    public Vector2 Tested { get; private set; }

    /// <summary>The frame the rows held were laid out in; -1 before any came back.</summary>
    public long Frame { get; private set; } = -1;

    /// <summary>The frame its row range last moved: a report from before it is about other rows.</summary>
    public long RangeMovedAt;

    /// <summary>Takes this tree's rows out of every tree's, as laid out in <paramref name="frame"/>.</summary>
    public void Take(ReadOnlySpan<Vector4> boxes, ReadOnlySpan<Vector2> positions, ReadOnlySpan<ResidentPointer> pointers,
        Vector2 tested, uint first, int count, long frame)
    {
        if (frame < RangeMovedAt || frame <= Frame || first + count > boxes.Length || first + count > positions.Length ||
            first + count > pointers.Length)
            return;

        if (_boxes.Length < count)
        {
            _boxes = new Vector4[Math.Max(count, _boxes.Length * 2)];
            _positions = new Vector2[_boxes.Length];
            _pointers = new ResidentPointer[_boxes.Length];
        }

        boxes.Slice((int)first, count).CopyTo(_boxes);
        positions.Slice((int)first, count).CopyTo(_positions);
        pointers.Slice((int)first, count).CopyTo(_pointers);
        Tested = tested;
        _count = count;
        Frame = frame;
    }

    public bool TryGet(int slot, out Vector4 box, out Vector2 position)
    {
        bool held = slot >= 0 && slot < _count;
        box = held ? _boxes[slot] : default;
        position = held ? _positions[slot] : default;
        return held;
    }

    public bool TryGet(int slot, out ResidentPointer pointer)
    {
        bool held = slot >= 0 && slot < _count;
        pointer = held ? _pointers[slot] : default;
        return held;
    }
}
