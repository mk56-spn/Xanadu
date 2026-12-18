using System;
using System.Collections.Generic;
using System.Numerics;
using Xanadu.GpuBridge;

namespace Xanadu.Ui.Systems.Canvas;

/// <summary>
/// <see cref="IResidentTree"/> on the host's GPU world (Docs/xslang/spine.md §8.6): a row is a CPU-mirrored entity
/// <c>firstEntityId + slot</c>, sent through <see cref="SpineCanvasBridge.UiRows"/> whole whenever any of its columns
/// moved, and <c>ui2d</c> lays it out, orders it and tests the pointer against it. Its columns are its own, or another
/// tree's watched (<see cref="Watch"/>) when it is kept beside that tree (<see cref="ResidentTee"/>). Its rows are a
/// block of <paramref name="mostRows"/> ids, which <see cref="SpineResidentTrees"/> hands out and flushes with the others.
/// </summary>
public sealed class SpineResidentTree(IGpuBridge bridge, uint treeIndex, uint firstEntityId, int mostRows) : IResidentTree, IResidentRowWatch
{
    private readonly Dictionary<string, IResidentColumn> _columns = new(StringComparer.Ordinal);
    private readonly Stack<int> _free = [];
    private readonly List<int> _dirtyRows = [];
    private readonly List<SpineUiRowUpdate> _rows = [];
    private readonly HashSet<uint> _despawns = [];
    private readonly List<(int Z, int Index, int Slot)> _ranking = [];

    private bool[] _alive = [], _dirty = [];
    private int[] _parent = [], _z = [];
    private uint[] _rank = [], _index = [], _seen = [], _generation = [];
    private Handle[] _item = [];
    private ResidentPaint[] _paint = [];
    private int _count;

    private Vector2 _pointer;
    private uint _presses;
    private long _frame;
    private long _laidFrame = -1;
    private SpineUiTreeMount _mount = new() { Basis = new Vector4(1f, 0f, 0f, 1f), Tint = Vector4.One, Clip = new Vector4(0f, 0f, 1920f, 1080f) };

    /// <summary>Slots given out so far, live or free: its rows are <c>firstEntityId</c> on for this many.</summary>
    public int SlotCount => _count;

    /// <summary>The world entity a slot's row is.</summary>
    public uint EntityOf(int slot) => firstEntityId + (uint)slot;

    public bool IsAlive(int slot) => (uint)slot < (uint)_count && _alive[slot];

    public Handle ItemOf(int slot) => _item[slot];

    public ResidentPaint PaintOf(int slot) => _paint[slot];

    /// <summary>How many rows a slot has held: a new row in it is a new entity to the world, which has none of the last one's components.</summary>
    public uint GenerationOf(int slot) => _generation[slot];

    /// <summary>Its z within the mount, as the last order gave it.</summary>
    public int ZOf(int slot) => _z[slot];

    public uint TreeIndex => treeIndex;

    public int Add(Handle item)
    {
        while (_free.Count > 0 && _alive[_free.Peek()])
            _free.Pop();
        int slot = _free.Count > 0 ? _free.Pop() : _count;
        AddAt(slot, item);
        return slot;
    }

    /// <summary>A new row at <paramref name="slot"/>, the one the tree it is kept beside gave out.</summary>
    public void AddAt(int slot, Handle item)
    {
        if (slot >= mostRows)
            throw new InvalidOperationException(
                $"UI tree {treeIndex} needs row {slot}, past its {mostRows} ids in the GPU world (SpineResidentTrees.TreeIds).");
        Grow(slot + 1);
        _count = Math.Max(_count, slot + 1);
        _despawns.Remove(EntityOf(slot));
        _alive[slot] = true;
        _generation[slot]++;
        _item[slot] = item;
        _parent[slot] = ResidentTree.NoParent;
        _paint[slot] = ResidentPaint.Rest(0);
        _rank[slot] = 0;
        _index[slot] = 0;
        _z[slot] = 0;
        foreach (IResidentColumn column in _columns.Values)
            column.Reset(slot);
        MarkDirty(slot);
    }

    public void Remove(int slot)
    {
        if (!IsAlive(slot))
            return;
        _alive[slot] = false;
        _item[slot] = default;
        _free.Push(slot);
        _despawns.Add(EntityOf(slot));
    }

    public void SetParent(int slot, int parent)
    {
        if (!IsAlive(slot) || _parent[slot] == parent)
            return;
        _parent[slot] = parent;
        MarkDirty(slot);
    }

    public void SetPaint(int slot, in ResidentPaint paint)
    {
        if (IsAlive(slot))
            _paint[slot] = paint;
    }

    public ResidentColumn<T> Column<T>(string name, T rest) where T : unmanaged
    {
        if (_columns.TryGetValue(name, out IResidentColumn? had))
            return (ResidentColumn<T>)had;
        var column = new ResidentColumn<T>(name, rest);
        column.Grow(_count);
        Watch(column);
        return column;
    }

    /// <summary>Reads <paramref name="column"/> for its rows, and sends a row again whenever the column sets it.</summary>
    public void Watch(IResidentColumn column)
    {
        if (_columns.TryGetValue(column.Name, out IResidentColumn? had) && had == column)
            return;
        _columns[column.Name] = column;
        column.Watch = this;
        for (int slot = 0; slot < _count; slot++)
            if (_alive[slot])
                MarkDirty(slot);
    }

    /// <summary>Lets go of every column: the tree it was kept beside went, and the next one brings its own.</summary>
    public void Unwatch()
    {
        foreach (IResidentColumn column in _columns.Values)
            if (column.Watch == this)
                column.Watch = null;
        _columns.Clear();
    }

    public void Touched(int row)
    {
        if (IsAlive(row))
            MarkDirty(row);
    }

    /// <summary>
    /// Takes the walk order: each row's index among its siblings, which lays them out (the GPU files the row there in
    /// its entity tree), and the paint order, ranked as the host's tree does: by z, then walk order, so the topmost
    /// hit wins.
    /// </summary>
    public void SetOrder(ReadOnlySpan<int> slots, ReadOnlySpan<int> z)
    {
        _ranking.Clear();
        foreach (int slot in slots)
            if (IsAlive(slot) && _parent[slot] >= 0)
                _seen[_parent[slot]] = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            int slot = slots[i];
            if (!IsAlive(slot))
                continue;
            _z[slot] = z[i];
            _ranking.Add((z[i], i, slot));
            uint index = _parent[slot] < 0 ? 0u : _seen[_parent[slot]]++;
            if (_index[slot] == index)
                continue;
            _index[slot] = index;
            MarkDirty(slot);
        }

        _ranking.Sort(static (a, b) => a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.Index.CompareTo(b.Index));
        for (int r = 0; r < _ranking.Count; r++)
        {
            int slot = _ranking[r].Slot;
            if (_rank[slot] == (uint)r)
                continue;
            _rank[slot] = (uint)r;
            MarkDirty(slot);
        }
    }

    /// <summary>The slots in paint order (z, then walk order), as the last <see cref="SetOrder"/> ranked them.</summary>
    public IEnumerable<int> Painted()
    {
        foreach ((int _, int _, int slot) in _ranking)
            if (IsAlive(slot))
                yield return slot;
    }

    /// <summary>
    /// Where the tree is drawn this frame: its place, tint and pixel clip (min x, y, max x, y), and its mount's z and
    /// sequence, which the GPU orders the trees' rows by.
    /// </summary>
    public void SetMount(Vector4 basis, Vector2 origin, Vector4 tint, Vector4 clip, int z, uint sequence)
    {
        _mount.Z = z;
        _mount.Sequence = sequence;
        _mount.Basis = basis;
        _mount.Origin = new Vector4(origin, 0f, 0f);
        _mount.Tint = tint;
        _mount.Clip = clip;
    }

    public Vector2 Pointer { set => _pointer = value; }
    public uint Presses { set => _presses = value; }
    public long Frame => _frame;
    public long LaidFrame => _laidFrame;

    public ResidentHit Hit
    {
        get
        {
            ReadOnlySpan<SpineHitRow> hits = bridge.ReadOutbox(SpineCanvasBridge.Hits);
            if (treeIndex >= (uint)hits.Length)
                return ResidentHit.None;
            uint bid = hits[(int)treeIndex].Bid;
            int slot = (int)(bid & 0xFFFFu);
            return new ResidentHit((bid >> 16) != 0u && IsAlive(slot) ? slot : -1, _pointer, Known: true);
        }
    }

    public bool TryLaid(int slot, out Vector4 box, out Vector2 position)
    {
        box = default;
        position = default;
        ReadOnlySpan<Vector4> boxes = bridge.ReadOutbox(SpineCanvasBridge.LaidBoxes);
        int at = (int)EntityOf(slot);
        if (!IsAlive(slot) || at >= boxes.Length)
            return false;
        box = boxes[at];
        position = new Vector2((box.X + box.Z) * 0.5f, (box.Y + box.W) * 0.5f);
        return true;
    }

    public bool TryPointed(int slot, out ResidentPointer pointer, out Vector2 tested)
    {
        pointer = default;
        tested = _pointer;
        ReadOnlySpan<ResidentPointer> pointers = bridge.ReadOutbox(SpineCanvasBridge.PointerIns);
        int at = (int)EntityOf(slot);
        if (!IsAlive(slot) || at >= pointers.Length)
            return false;
        pointer = pointers[at];
        return true;
    }

    /// <summary>
    /// Adds the rows that moved (whole) and the rows given back to <paramref name="rows"/>, and gives its mount;
    /// <paramref name="live"/> is false for a tree no mount holds, whose rows only leave.
    /// </summary>
    internal SpineUiTreeMount Flush(long frameIndex, List<SpineUiRowUpdate> rows, bool live)
    {
        _frame = frameIndex;
        if (bridge.OutboxFrame >= 0)
            _laidFrame = Math.Max(_laidFrame, bridge.OutboxFrame);

        foreach (uint id in _despawns)
            rows.Add(new SpineUiRowUpdate { EntityId = id, Flags = SpineCanvasBridge.UiFlagDespawn });
        _despawns.Clear();

        var columns = new SpineRowColumns(_columns);
        foreach (int slot in _dirtyRows)
        {
            _dirty[slot] = false;
            if (_alive[slot])
                rows.Add(columns.Row(slot, EntityOf(slot), _parent[slot] < 0 ? 0xFFFFFFFFu : EntityOf(_parent[slot]), treeIndex, _index[slot], _rank[slot]));
        }

        _dirtyRows.Clear();
        SpineUiTreeMount mount = _mount;
        mount.Origin.Z = _pointer.X;
        mount.Origin.W = _pointer.Y;
        mount.FirstRow = firstEntityId;
        mount.DrawnThisFrame = live ? 1u : 0u;
        mount.Rows = (uint)_count;
        mount.Presses = _presses;
        return mount;
    }

    private void MarkDirty(int slot)
    {
        if (_dirty[slot])
            return;
        _dirty[slot] = true;
        _dirtyRows.Add(slot);
    }

    private void Grow(int size)
    {
        if (_alive.Length >= size)
            return;
        int next = Math.Max(size, Math.Max(64, _alive.Length * 2));
        Array.Resize(ref _alive, next);
        Array.Resize(ref _dirty, next);
        Array.Resize(ref _parent, next);
        Array.Resize(ref _z, next);
        Array.Resize(ref _rank, next);
        Array.Resize(ref _index, next);
        Array.Resize(ref _seen, next);
        Array.Resize(ref _generation, next);
        Array.Resize(ref _item, next);
        Array.Resize(ref _paint, next);
        foreach (IResidentColumn column in _columns.Values)
            column.Grow(next);
    }
}
