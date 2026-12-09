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
    private bool[] _foreign = [], _look = [];
    private readonly Stack<int> _free = [];
    private int _slotCount;

    /// <summary>Its rows on the GPU, a column per component; the canvas stack's systems read them.</summary>
    public readonly ResidentRows Rows = new();

    /// <summary>The frame each row was last given out, so a hit read back from before then names nothing.</summary>
    private long[] _givenAt = [];

    /// <summary>The renderer's frame, which a row given out now is stamped with.</summary>
    public long Frame { get; set; }

    private int[] _order = [], _z = [];
    private int _orderCount;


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

    /// <summary>
    /// The stage line (Docs/xslang/spine.md §8.6): plain slots at this z or above make no piece, as the Spine draws
    /// them; they are still ranked, laid out and hit tested here.
    /// </summary>
    public int SpineFrom = int.MaxValue;

    /// <summary>Whether a material has a look on the Spine (<see cref="Kept.SpineLooks"/>); null while there is no GPU world.</summary>
    public Func<CanvasMaterial, bool>? Looks;

    /// <summary>
    /// Whether the host's GPU world draws the slot instead of this tree: a plain item, or one foreign only for a material
    /// with a look (<see cref="IsLook"/>), at or above the stage line.
    /// </summary>
    public bool OnSpine(int slot, int z) => z >= SpineFrom && _items[slot] is not null && (!_foreign[slot] || _look[slot]);

    /// <summary>The slot's item is foreign only for its material, and the material has a look on the Spine.</summary>
    public bool IsLook(int slot) => _look[slot];

    private bool LookOf(CanvasItem? item) => item is not null && ForeignPlace.OnlyMaterial(item) && Looks?.Invoke(item.Material!) == true;

    /// <summary>Its ranges in the canvas stack's lists and its frame place, kept by the renderer.</summary>
    public Friflo.Engine.ECS.Entity Gpu;

    /// <summary>Its place in the canvas stack's <c>trees</c>, which every entry names.</summary>
    public uint Index;

    public Vector2 Pointer { get; set; }

    public uint Presses { get; set; }

    public ResidentHit Hit { get; set; } = ResidentHit.None;

    /// <summary>Its rows as the GPU's layout last left them.</summary>
    public readonly ResidentLaid Laid = new();

    public long LaidFrame => Laid.Frame;

    public bool TryLaid(int slot, out Vector4 box, out Vector2 position) =>
        Laid.TryGet(slot, out box, out position) & HeldSince(slot, Laid.Frame);

    public bool TryPointed(int slot, out ResidentPointer pointer, out Vector2 tested)
    {
        tested = Laid.Tested;
        return Laid.TryGet(slot, out pointer) & HeldSince(slot, Laid.Frame);
    }
    public readonly SentPointers Sent = new();

    public CanvasItem? ItemAt(int slot) => _items[slot];

    /// <summary>Whether <paramref name="slot"/> was given out before <paramref name="frame"/>, so a hit from then names it.</summary>
    public bool HeldSince(int slot, long frame) => slot >= 0 && slot < _slotCount && _givenAt[slot] <= frame;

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

        Rows.Reset(slot, Index);
        _givenAt[slot] = Frame;
        _textures.Remove(slot);
        _foreign[slot] = item is not null && ForeignPlace.Is(item);
        _look[slot] = LookOf(item);
        Recorded.Add(slot);
        PlanDirty = true;
        return slot;
    }

    public void Remove(int slot)
    {
        Forget(slot);
        // Every column back to rest: a freed container would otherwise still lay out the rows its old links name.
        Rows.Reset(slot, Index);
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
        // A freed row neither draws nor takes the pointer: hidden, once its record goes again.
        Rows.TouchItem(slot);
        PlanDirty = true;
    }

    /// <summary>Lets go of every item, when the mount goes.</summary>
    public void ForgetAll()
    {
        for (int slot = 0; slot < _slotCount; slot++)
            Forget(slot);
    }

    public void SetParent(int slot, int parent) => Rows.Parents.Set(slot, parent < 0 ? ResidentRows.NoParent : (uint)parent);

    public void SetPaint(int slot, in ResidentPaint paint) => Rows.Paints.Set(slot, GpuPaint.Of(paint));

    public ResidentColumn<T> Column<T>(string name, T rest) where T : unmanaged => Rows.Column(name, rest);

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

        bool foreign = ForeignPlace.Is(item), look = LookOf(item);
        if (foreign != _foreign[slot] || look != _look[slot])
        {
            _foreign[slot] = foreign;
            _look[slot] = look;
            PlanDirty = true;
        }

        Recorded.Add(slot);
        Rows.TouchItem(slot);
    }

    /// <summary>After the renderer made the item's pool range current: the record takes it, and a new size or texture set moves the layout.</summary>
    public void Placed(int slot)
    {
        if (_items[slot] is not { } item)
            return;

        if (Rows.Items[slot].Count != (uint)item.Primitives.Count || !SameTextures(slot, item))
            LayoutDirty = true;
        Rows.TouchItem(slot);
    }

    private readonly Dictionary<int, ulong[]> _textures = [];

    private bool SameTextures(int slot, CanvasItem item)
    {
        if (_textures.TryGetValue(slot, out ulong[]? known) && known.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(item.LocalTextures)))
            return true;

        _textures[slot] = [.. item.LocalTextures];
        return false;
    }

    /// <summary>Builds the touched rows' item records, before the rows go up.</summary>
    public void WriteItems() => Rows.WriteItems(ItemAt);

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

            if (OnSpine(slot, _z[i]))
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

    /// <summary>Its shape by level: depths, child ranges and the rows with children at each level.</summary>
    public readonly ResidentLevels Shape = new();

    /// <summary>
    /// Ranks every ordered slot by z, then walk order: what paints over what, so the topmost hit wins; and works out
    /// its shape by level (<see cref="ResidentLevels"/>).
    /// </summary>
    private void Rank()
    {
        Shape.Build(_order.AsSpan(0, _orderCount), Rows, _slotCount);
        _interval.Clear();
        for (int i = 0; i < _orderCount; i++)
            _interval.Add((_z[i], i, _order[i]));
        _interval.Sort(static (a, b) => a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.Index.CompareTo(b.Index));
        for (int r = 0; r < _interval.Count; r++)
        {
            int slot = _interval[r].Slot;
            if (Rows.Ranks[slot] != (uint)r)
                Rows.Ranks.Set(slot, (uint)r);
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
        Array.Resize(ref _foreign, next);
        Array.Resize(ref _look, next);
        Array.Resize(ref _givenAt, next);
        Rows.Grow(next);
    }
}
