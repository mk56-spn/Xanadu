using System;
using System.Collections.Generic;
using System.Numerics;
using Xanadu.GpuBridge;

namespace Xanadu.Ui.Systems.Canvas;

/// <summary>
/// <see cref="IResidentTree"/> backed directly by <see cref="IGpuBridge"/> (Docs/xslang/spine.md §8.3):
/// mirrors only changed UI entity rows through <see cref="SpineCanvasBridge.UiRows"/>, writes tree mount and level
/// shape inboxes, and reads hits, laid boxes, and pointer coordinates back from <see cref="IGpuBridge.ReadOutbox{T}"/>.
/// </summary>
public sealed class SpineResidentTree(IGpuBridge bridge, uint treeIndex = 0u, uint firstEntityId = 0u) : IResidentTree
{
    private sealed class SlotState
    {
        public bool Alive;
        public int Parent = ResidentTree.NoParent;
        public Handle Item;
        public ResidentPaint Paint;
        public uint Rank;
        public bool Dirty = true;
    }

    private readonly IGpuBridge _bridge = bridge;
    private readonly uint _treeIndex = treeIndex;
    private readonly uint _firstEntityId = firstEntityId;
    private readonly List<SlotState> _slots = [];
    private readonly Stack<int> _free = [];
    private readonly Dictionary<string, IResidentColumn> _columns = new(StringComparer.Ordinal);
    private readonly List<SpineUiRowUpdate> _dirtyRows = [];
    private readonly List<uint> _despawns = [];

    private Vector2 _pointer;
    private uint _presses;
    private long _frame;
    private long _laidFrame = -1;

    public int Add(Handle item)
    {
        int slot;
        if (_free.Count > 0)
        {
            slot = _free.Pop();
            _slots[slot] = new SlotState { Alive = true, Item = item, Paint = ResidentPaint.Rest(0), Dirty = true };
            foreach (IResidentColumn col in _columns.Values)
                col.Reset(slot);
        }
        else
        {
            slot = _slots.Count;
            _slots.Add(new SlotState { Alive = true, Item = item, Paint = ResidentPaint.Rest(0), Dirty = true });
            foreach (IResidentColumn col in _columns.Values)
                col.Grow(_slots.Count);
        }
        return slot;
    }

    public void Remove(int slot)
    {
        if ((uint)slot >= (uint)_slots.Count || !_slots[slot].Alive)
            return;
        _slots[slot].Alive = false;
        _slots[slot].Dirty = false;
        _free.Push(slot);
        _despawns.Add(_firstEntityId + (uint)slot);
    }

    public void SetParent(int slot, int parent)
    {
        if ((uint)slot >= (uint)_slots.Count || !_slots[slot].Alive)
            return;
        if (_slots[slot].Parent == parent)
            return;
        _slots[slot].Parent = parent;
        _slots[slot].Dirty = true;
    }

    public void SetPaint(int slot, in ResidentPaint paint)
    {
        if ((uint)slot >= (uint)_slots.Count || !_slots[slot].Alive)
            return;
        if (_slots[slot].Paint == paint)
            return;
        _slots[slot].Paint = paint;
        _slots[slot].Dirty = true;
    }

    public ResidentColumn<T> Column<T>(string name, T rest) where T : unmanaged
    {
        if (_columns.TryGetValue(name, out IResidentColumn? existing) && existing is ResidentColumn<T> typed)
            return typed;
        var col = new ResidentColumn<T>(name, rest);
        if (_slots.Count > 0)
            col.Grow(_slots.Count);
        _columns[name] = col;
        return col;
    }

    public void SetOrder(ReadOnlySpan<int> slots, ReadOnlySpan<int> z)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            int s = slots[i];
            if ((uint)s < (uint)_slots.Count && _slots[s].Alive)
            {
                uint rank = (uint)i;
                if (_slots[s].Rank != rank)
                {
                    _slots[s].Rank = rank;
                    _slots[s].Dirty = true;
                }
            }
        }
    }

    public Vector2 Pointer { set => _pointer = value; }
    public uint Presses { set => _presses = value; }
    public long Frame => _frame;
    public long LaidFrame => _laidFrame;

    public ResidentHit Hit
    {
        get
        {
            ReadOnlySpan<SpineHitRow> hits = _bridge.ReadOutbox(SpineCanvasBridge.Hits);
            if (_treeIndex >= (uint)hits.Length)
                return ResidentHit.None;
            SpineHitRow row = hits[(int)_treeIndex];
            if ((row.Bid >> 16) == 0u)
                return new ResidentHit(-1, _pointer, Known: true);
            int slot = (int)(row.Bid & 0xFFFFu);
            if ((uint)slot >= (uint)_slots.Count || !_slots[slot].Alive)
                return new ResidentHit(-1, _pointer, Known: true);
            return new ResidentHit(slot, _pointer, Known: true);
        }
    }

    public bool TryLaid(int slot, out Vector4 box, out Vector2 position)
    {
        box = default;
        position = default;
        if ((uint)slot >= (uint)_slots.Count || !_slots[slot].Alive)
            return false;
        ReadOnlySpan<Vector4> boxes = _bridge.ReadOutbox(SpineCanvasBridge.LaidBoxes);
        int idx = (int)(_firstEntityId + (uint)slot);
        if ((uint)idx >= (uint)boxes.Length)
            return false;
        box = boxes[idx];
        position = new Vector2((box.X + box.Z) * 0.5f, (box.Y + box.W) * 0.5f);
        return true;
    }

    public bool TryPointed(int slot, out ResidentPointer pointer, out Vector2 tested)
    {
        pointer = default;
        tested = _pointer;
        if ((uint)slot >= (uint)_slots.Count || !_slots[slot].Alive)
            return false;
        ReadOnlySpan<ResidentPointer> pins = _bridge.ReadOutbox(SpineCanvasBridge.PointerIns);
        int idx = (int)(_firstEntityId + (uint)slot);
        if ((uint)idx >= (uint)pins.Length)
            return false;
        pointer = pins[idx];
        return true;
    }

    /// <summary>Stages dirty row updates, despawns, and tree mount metadata into <see cref="IGpuBridge"/>.</summary>
    public void FlushToBridge(long frameIndex)
    {
        _frame = frameIndex;
        if (_bridge.ReadOutbox(SpineCanvasBridge.LaidBoxes).Length > 0)
            _laidFrame = Math.Max(_laidFrame, frameIndex - 1);

        _dirtyRows.Clear();
        for (int i = 0; i < _despawns.Count; i++)
            _dirtyRows.Add(new SpineUiRowUpdate { EntityId = _despawns[i], Flags = SpineCanvasBridge.UiFlagDespawn });
        _despawns.Clear();

        ResidentColumn<Vector4>? boxes = TryCol<Vector4>("boxes");
        ResidentColumn<Vector2>? positions = TryCol<Vector2>("positions");
        ResidentColumn<float>? turns = TryCol<float>("turns");
        ResidentColumn<float>? opacities = TryCol<float>("opacities");
        ResidentColumn<uint>? hidden = TryCol<uint>("hidden");
        ResidentColumn<uint>? takesInput = TryCol<uint>("takesInput");
        ResidentColumn<uint>? clips = TryCol<uint>("clips");
        ResidentColumn<uint>? ignores = TryCol<uint>("ignoresLayout");

        for (int s = 0; s < _slots.Count; s++)
        {
            SlotState st = _slots[s];
            if (!st.Alive || !st.Dirty)
                continue;
            st.Dirty = false;

            uint flags = 0u;
            if (ignores is not null && ignores[s] != 0u) flags |= SpineCanvasBridge.UiFlagIgnores;
            if (clips is not null && clips[s] != 0u) flags |= SpineCanvasBridge.UiFlagClips;
            if (hidden is not null && hidden[s] != 0u) flags |= SpineCanvasBridge.UiFlagHidden;
            if (takesInput is not null && takesInput[s] != 0u) flags |= SpineCanvasBridge.UiFlagTakesInput;

            Vector2 pos = positions is not null ? positions[s] : Vector2.Zero;
            float turn = turns is not null ? turns[s] : 0f;
            float opacity = opacities is not null ? opacities[s] : 1f;

            _dirtyRows.Add(new SpineUiRowUpdate
            {
                EntityId = _firstEntityId + (uint)s,
                ParentId = st.Parent < 0 ? 0xFFFFFFFFu : _firstEntityId + (uint)st.Parent,
                Owner = _treeIndex,
                Rank = st.Rank,
                Flags = flags,
                Box = boxes is not null ? boxes[s] : default,
                PosTurnOpacity = new Vector4(pos.X, pos.Y, turn, opacity),
                PoseBasis = new Vector4(1f, 0f, 0f, 1f),
                TweenOffsetScale = new Vector4(0f, 0f, 1f, 1f),
                TweenTurnFade = new Vector4(0f, 1f, 0f, 0f),
            });
        }

        if (_dirtyRows.Count > 0)
        {
            Span<SpineUiRowUpdate> dst = _bridge.WriteInbox(SpineCanvasBridge.UiRows, _dirtyRows.Count);
            for (int i = 0; i < _dirtyRows.Count; i++)
                dst[i] = _dirtyRows[i];
        }

        int liveEnd = (int)(_firstEntityId + (uint)_slots.Count);
        if (_bridge.CpuEntities < liveEnd)
            _bridge.CpuEntities = liveEnd;

        Span<SpineUiTreeMount> mounts = _bridge.WriteInbox(SpineCanvasBridge.UiTrees, (int)_treeIndex + 1);
        mounts[(int)_treeIndex] = new SpineUiTreeMount
        {
            Basis = new Vector4(1f, 0f, 0f, 1f),
            Origin = new Vector4(0f, 0f, _pointer.X, _pointer.Y),
            Tint = Vector4.One,
            Clip = new Vector4(0f, 0f, 1920f, 1080f),
            FirstRow = _firstEntityId,
            DrawnThisFrame = 1u,
            Rows = (uint)_slots.Count,
            Presses = _presses,
        };

        _bridge.SetScalar("uiRowCount", (uint)_slots.Count);
        _bridge.SetScalar("uiHitFrame", (uint)frameIndex);
    }

    private ResidentColumn<T>? TryCol<T>(string name) where T : unmanaged =>
        _columns.TryGetValue(name, out IResidentColumn? obj) && obj is ResidentColumn<T> col ? col : null;
}
