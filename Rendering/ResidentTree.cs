using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering;

/// <summary>
/// A mount's tree kept on the GPU (Docs/host.md §5.3): what the mount
/// sent, the items behind its slots, and what follows from them, worked out
/// again only when something changed: the plan (segments and foreign pieces,
/// when the order or an item's kind moves) and the layout (each entry's place
/// and texture slots, when a recording's size or textures move).
/// </summary>
internal sealed class HostResidentTree(CanvasTree canvas) : IResidentTree
{
    public const int Slots = 8;

    private CanvasItem?[] _items = [];
    private ResidentNode[] _nodes = [];
    private bool[] _foreign = [];
    private bool[] _dirty = [];
    private readonly Stack<int> _free = [];
    private int _slotCount;

    /// <summary>Slots whose record changed since the GPU last heard.</summary>
    public readonly List<int> DirtySlots = [];

    public GpuResidentNode[] Records = [];

    private int[] _order = [], _z = [];
    private int _orderCount;

    /// <summary>Each slot's place in the tree's paint order (by z, then walk order), which the hit test ranks by.</summary>
    private uint[] _rank = [];

    public readonly List<ResidentPiece> Pieces = [];
    public readonly List<int> Sorted = [];

    /// <summary>One per <see cref="Sorted"/> slot, and the texture slots and run textures they point into.</summary>
    public readonly List<GpuResidentEntry> Entries = [];
    public readonly List<uint> RunSlots = [];
    public readonly List<ulong> RunTextures = [];

    /// <summary>Slots whose recording may have changed: their pool range is checked before the frame builds.</summary>
    public readonly List<int> Recorded = [];

    public bool PlanDirty = true, LayoutDirty = true;

    /// <summary>Set when the layout was worked out again this frame, so it goes up.</summary>
    public bool LayoutChanged;

    public int PoolEpoch = -1;

    public int SlotCount => _slotCount;

    /// <summary>Its ranges in the canvas stack's lists and its frame place, kept by the renderer.</summary>
    public Friflo.Engine.ECS.Entity Gpu;

    /// <summary>Its place in the canvas stack's <c>trees</c>, which every entry names.</summary>
    public uint Index;

    public Vector2 Pointer { get; set; }

    public ResidentHit Hit { get; set; } = ResidentHit.None;
    public readonly SentPointers Sent = new();

    public CanvasItem? ItemAt(int slot) => _items[slot];

    public ResidentNode NodeAt(int slot) => _nodes[slot];

    public int Add(Handle handle)
    {
        int slot = _free.Count > 0 ? _free.Pop() : _slotCount++;
        Grow(slot + 1);
        CanvasItem? item = canvas.Item(handle);
        if (item is { ResidentOwner: { } other })
            other.Forget(item.ResidentSlot);
        _items[slot] = item;
        if (item is not null)
        {
            item.ResidentOwner = this;
            item.ResidentSlot = slot;
        }

        _nodes[slot] = default;
        _textures.Remove(slot);
        _foreign[slot] = item is not null && ForeignPlace.Is(item);
        Recorded.Add(slot);
        PlanDirty = true;
        return slot;
    }

    public void Remove(int slot)
    {
        Forget(slot);
        _free.Push(slot);
        PlanDirty = true;
    }

    /// <summary>Lets go of a slot's item (removed, or the item freed): it draws nothing from now on.</summary>
    public void Forget(int slot)
    {
        if (_items[slot] is { } item && item.ResidentOwner == this)
        {
            item.ResidentOwner = null;
            item.ResidentSlot = -1;
        }

        _items[slot] = null;
        // Its record goes again, empty: a freed slot must neither draw nor take the pointer.
        _nodes[slot] = default;
        MarkRecord(slot);
        PlanDirty = true;
    }

    /// <summary>Lets go of every item, when the mount goes.</summary>
    public void ForgetAll()
    {
        for (int slot = 0; slot < _slotCount; slot++)
            Forget(slot);
    }

    public void Set(int slot, in ResidentNode node)
    {
        _nodes[slot] = node;
        MarkRecord(slot);
    }

    public void SetOrder(ReadOnlySpan<int> slots, ReadOnlySpan<int> z)
    {
        if (_order.Length < slots.Length)
        {
            _order = new int[Math.Max(slots.Length, _order.Length * 2)];
            _z = new int[_order.Length];
        }

        slots.CopyTo(_order);
        z.CopyTo(_z);
        _orderCount = slots.Length;
        PlanDirty = true;
    }

    /// <summary>The item changed its own place, look, kind or recording: its record is written again and its kind checked.</summary>
    public void Touched(int slot)
    {
        if (_items[slot] is not { } item)
            return;

        bool foreign = ForeignPlace.Is(item);
        if (foreign != _foreign[slot])
        {
            _foreign[slot] = foreign;
            PlanDirty = true;
        }

        Recorded.Add(slot);
        MarkRecord(slot);
    }

    /// <summary>After the renderer made the item's pool range current: the record takes it, and a new size or texture set moves the layout.</summary>
    public void Placed(int slot)
    {
        if (_items[slot] is not { } item)
            return;

        ref GpuResidentNode record = ref Records[slot];
        if (record.Count != (uint)item.Primitives.Count || !SameTextures(slot, item))
            LayoutDirty = true;
        MarkRecord(slot);
    }

    private readonly Dictionary<int, ulong[]> _textures = [];

    private bool SameTextures(int slot, CanvasItem item)
    {
        if (_textures.TryGetValue(slot, out ulong[]? known) && known.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(item.LocalTextures)))
            return true;

        _textures[slot] = [.. item.LocalTextures];
        return false;
    }

    private void MarkRecord(int slot)
    {
        if (_dirty[slot])
            return;

        _dirty[slot] = true;
        DirtySlots.Add(slot);
    }

    /// <summary>Writes the dirty slots' records from their nodes and items, and clears the marks.</summary>
    public void WriteRecords()
    {
        foreach (int slot in DirtySlots)
        {
            _dirty[slot] = false;
            ResidentNode node = _nodes[slot];
            CanvasItem? item = _items[slot];
            ref GpuResidentNode r = ref Records[slot];
            r.Basis = new Vector4(node.Local.X.X, node.Local.X.Y, node.Local.Y.X, node.Local.Y.Y);
            r.Origin = new Vector4(node.Local.Origin.X, node.Local.Origin.Y, node.Opacity, 0);
            r.Clip = new Vector4(node.Clip.Position.X, node.Clip.Position.Y, node.Clip.End.X, node.Clip.End.Y);
            r.Parent = node.Parent < 0 ? GpuResidentNode.NoParent : (uint)node.Parent;
            r.Flags = node.Clips ? GpuResidentNode.Clips : 0;
            r.Paint = GpuPaint.Of(node.Paint);
            r.Box = new Vector4(node.Box.Position.X, node.Box.Position.Y, node.Box.End.X, node.Box.End.Y);
            r.Rank = _rank[slot];
            r.Generation = node.Generation;
            r.Tree = Index;
            if (node.TakesInput)
                r.Flags |= GpuResidentNode.TakesInput;
            if (item is null)
            {
                r.Flags |= GpuResidentNode.Hidden;
                r.Count = 0;
                continue;
            }

            Transform2D t = item.Transform;
            Color tint = item.Modulate * item.SelfModulate;
            r.ItemBasis = new Vector4(t.X.X, t.X.Y, t.Y.X, t.Y.Y);
            r.ItemOrigin = new Vector4(t.Origin.X, t.Origin.Y, 0, 0);
            r.ItemTint = new Vector4(tint.R, tint.G, tint.B, tint.A);
            r.ItemClip = new Vector4(item.CustomRect.Position.X, item.CustomRect.Position.Y, item.CustomRect.End.X, item.CustomRect.End.Y);
            if (item.Clip && item.UseCustomRect)
                r.Flags |= GpuResidentNode.ItemClips;
            if (!item.Visible)
                r.Flags |= GpuResidentNode.Hidden;
            r.PoolStart = (uint)Math.Max(0, item.PoolStart);
            r.Count = (uint)item.Primitives.Count;
        }
    }

    // ---- Plan and layout ----------------------------------------------------

    private readonly List<(int Z, int Index, int Slot)> _interval = [];

    /// <summary>
    /// Cuts the order into pieces: between foreign items, the plain ones grouped
    /// by z (in walk order within each), so sorting the frame's entries by z
    /// draws exactly as the walk did.
    /// </summary>
    public void Plan()
    {
        PlanDirty = false;
        LayoutDirty = true;
        Pieces.Clear();
        Sorted.Clear();
        _interval.Clear();
        for (int i = 0; i < _orderCount; i++)
        {
            int slot = _order[i];
            if (_items[slot] is null)
                continue;

            if (!_foreign[slot])
            {
                _interval.Add((_z[i], i, slot));
                continue;
            }

            Flush();
            Pieces.Add(new ResidentPiece { Tree = this, Foreign = true, Z = _z[i], Slot = slot, Index = Pieces.Count });
        }

        Flush();
        Rank();
    }

    /// <summary>Ranks every ordered slot by z, then walk order: what paints over what, so the topmost hit wins.</summary>
    private void Rank()
    {
        _interval.Clear();
        for (int i = 0; i < _orderCount; i++)
            _interval.Add((_z[i], i, _order[i]));
        _interval.Sort(static (a, b) => a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.Index.CompareTo(b.Index));
        for (int r = 0; r < _interval.Count; r++)
        {
            int slot = _interval[r].Slot;
            if (_rank[slot] == (uint)r)
                continue;
            _rank[slot] = (uint)r;
            MarkRecord(slot);
        }

        _interval.Clear();
    }

    private void Flush()
    {
        if (_interval.Count == 0)
            return;

        _interval.Sort(static (a, b) => a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.Index.CompareTo(b.Index));
        int from = 0;
        while (from < _interval.Count)
        {
            int z = _interval[from].Z, to = from;
            var piece = new ResidentPiece { Tree = this, Z = z, Start = Sorted.Count, Index = Pieces.Count };
            while (to < _interval.Count && _interval[to].Z == z)
                Sorted.Add(_interval[to++].Slot);
            piece.Count = to - from;
            Pieces.Add(piece);
            from = to;
        }

        _interval.Clear();
    }

    /// <summary>
    /// Each segment's entries: where every item's primitives land in the piece,
    /// and its textures in runs of up to <see cref="Slots"/>, as the CPU path cuts them.
    /// </summary>
    public void Layout()
    {
        LayoutDirty = false;
        LayoutChanged = true;
        Entries.Clear();
        RunSlots.Clear();
        RunTextures.Clear();
        foreach (ResidentPiece piece in Pieces)
        {
            piece.Runs.Clear();
            piece.Primitives = 0;
            if (piece.Foreign)
                continue;

            uint at = 0, runStart = 0;
            int runFirst = -1, runUsed = 0;
            for (int i = piece.Start; i < piece.Start + piece.Count; i++)
            {
                int slot = Sorted[i];
                CanvasItem item = _items[slot]!;
                List<ulong> textures = item.LocalTextures;
                if (runFirst < 0 || !Fits(runFirst, runUsed, textures))
                {
                    if (runFirst >= 0 && at > runStart)
                        piece.Runs.Add((runStart, at - runStart, runFirst));
                    runStart = at;
                    runFirst = RunTextures.Count;
                    runUsed = 0;
                    for (int s = 0; s < Slots; s++)
                        RunTextures.Add(0);
                }

                int slotBase = RunSlots.Count;
                foreach (ulong texture in textures)
                    RunSlots.Add((uint)Math.Max(0, SlotIn(runFirst, ref runUsed, texture)));
                Entries.Add(new GpuResidentEntry { Slot = (uint)slot, Out = at, SlotBase = (uint)slotBase, Piece = (uint)piece.Index, Tree = Index });
                at += (uint)item.Primitives.Count;
            }

            if (runFirst >= 0 && at > runStart)
                piece.Runs.Add((runStart, at - runStart, runFirst));
            piece.Primitives = at;
        }
    }

    private bool Fits(int first, int used, List<ulong> textures)
    {
        int extra = 0;
        foreach (ulong texture in textures)
        {
            if (RunTextures.IndexOf(texture, first, used) < 0)
                extra++;
        }

        return used + extra <= Slots;
    }

    private int SlotIn(int first, ref int used, ulong texture)
    {
        int at = RunTextures.IndexOf(texture, first, used);
        if (at >= 0)
            return at - first;
        if (used == Slots)
            return -1;

        RunTextures[first + used] = texture;
        return used++;
    }

    private void Grow(int size)
    {
        if (_items.Length >= size)
            return;

        int next = Math.Max(size, Math.Max(64, _items.Length * 2));
        Array.Resize(ref _items, next);
        Array.Resize(ref _nodes, next);
        Array.Resize(ref _foreign, next);
        Array.Resize(ref _dirty, next);
        Array.Resize(ref Records, next);
        Array.Resize(ref _rank, next);
    }
}
