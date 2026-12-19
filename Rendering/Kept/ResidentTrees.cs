using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using Xanadu.Rendering.Gpu;
using Xanadu.Ui.Systems.Canvas;
using Color = Xanadu.Core.Maths.Color;
using Rect = MoonWorks.Graphics.Rect;

namespace Xanadu.Rendering.Kept;

/// <summary>The mount whose resident tree an entity holds.</summary>
/// <remarks>Indexed as <c>object</c>: Friflo indexes a class or a struct value, and an interface is neither.</remarks>
internal struct ResidentOf(ICanvasMount owner) : IIndexedComponent<object>
{
    public ICanvasMount Owner = owner;

    public readonly object GetIndexedValue() => Owner;
}

/// <summary>A run of one of the canvas stack's shared lists a tree holds: where it starts, and room for how many.</summary>
internal struct StoreRange
{
    public uint Base, Capacity;
}

/// <summary>A resident tree's GPU side: its ranges in the canvas stack's lists, and where it draws this frame.</summary>
internal struct ResidentGpu(HostResidentTree tree, IResidentTree face) : IComponent
{
    public HostResidentTree Tree = tree;

    /// <summary>What the mount writes to: the tree, or the tree kept beside its rows in the GPU world (<see cref="ResidentTee"/>).</summary>
    public IResidentTree Face = face;
    public StoreRange Rows, Entries, RunSlots;

    public Transform2D Transform;
    public Color Modulate;
    public Rect Clip;
    public uint InstanceBase, PieceBase;

    /// <summary>Its mount's z, and when the walk reached it: the order trees paint in where their z ties.</summary>
    public int Z, Sequence;

    /// <summary>The frame it was last drawn; only trees drawn this frame are sent and resolved.</summary>
    public long DrawnFrame = -1;
}

/// <summary>
/// Resident trees (Docs/host.md §5.3): a mount's items kept on the GPU, placed by the canvas stack's <c>resolve</c>
/// pass from their records, so the CPU neither walks nor places them. A tree is an entity per mount; every tree is
/// a range of the stack's shared lists (nodes, entries, run slots), as recordings are of the pool, so one dispatch
/// resolves them all. Each frame the trees drawn send what changed and resolve into instances after the CPU's.
/// </summary>
internal sealed class ResidentTrees(CanvasTree canvas, EntityStore store)
{
    /// <summary>Makes a new tree's face: itself, or a tee onto the GPU world (<see cref="SpineUi"/>).</summary>
    public Func<HostResidentTree, IResidentTree>? Face;

    /// <summary>A tree let go of, for whoever keeps its rows elsewhere.</summary>
    public event Action<HostResidentTree>? Dropped;

    [StructLayout(LayoutKind.Sequential)]
    private struct Piece
    {
        public uint OutBase, DepthBase, OpaqueBase, Unused;
    }

    /// <summary>The stack's <c>TreeMount</c>: the mount's place, tint and clip, and the tree's ranges.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Mount
    {
        public Vector4 Basis, Origin, Tint, Clip;
        public uint NodeBase, EntryBase, EntryCount, InstanceBase;
        public uint PieceBase, RunSlotBase, Drawn, Slots;
        public uint Presses, Unused1, Unused2, Unused3;
    }

    /// <summary>A row of the stack's reported <c>hits</c>: the topmost input row's rank + 1, the row, unused, the frame tested.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct HitRow
    {
        public uint Rank, Slot, Unused, Frame;
    }

    /// <summary>Wasted room a store may hold, and its share of the store, before every tree takes fresh ranges.</summary>
    private const uint WasteFloor = 1 << 14;

    private readonly ArchetypeQuery<ResidentGpu> _trees = store.Query<ResidentGpu>();
    private readonly List<Piece> _pieces = [];
    private readonly List<Mount> _mounts = [];
    private readonly HitRow[] _hitRows = new HitRow[64];
    private readonly Stack<uint> _freeIndices = [];
    private uint _nextIndex;
    private Stores _stores;
    private long _frame;

    /// <summary>How far each shared list is taken, and how much of that is no tree's any more.</summary>
    private struct Stores
    {
        public uint Rows, Entries, RunSlots, Waste;
    }

    /// <summary>A new frame: hands each tree the GPU's newest hit, and tells it which of its items changed since the last.</summary>
    public void BeginFrame(CanvasMaterial canvasStack)
    {
        _frame++;
        Hits(canvasStack);
        foreach (CanvasItem item in canvas.Touched)
        {
            item.IsTouched = false;
            item.ResidentOwner?.Touched(item.ResidentSlot);
        }

        canvas.Touched.Clear();
    }

    /// <summary>The mount's tree (its face: what the mount writes to), made the first time it asks.</summary>
    public IResidentTree For(ICanvasMount owner)
    {
        Entity entity = Find(owner);
        if (!entity.IsNull)
            return entity.GetComponent<ResidentGpu>().Face;

        var tree = new HostResidentTree(canvas) { Index = _freeIndices.Count > 0 ? _freeIndices.Pop() : _nextIndex++ };
        tree.Gpu = store.CreateEntity(new ResidentOf(owner), new ResidentGpu(tree, tree));
        IResidentTree face = Face?.Invoke(tree) ?? tree;
        tree.Gpu.GetComponent<ResidentGpu>().Face = face;
        return face;
    }

    /// <summary>A mount taken down takes its tree with it; its ranges are waste until the stores start again.</summary>
    public void Drop(ICanvasMount owner)
    {
        Entity entity = Find(owner);
        if (entity.IsNull)
            return;

        ResidentGpu gpu = entity.GetComponent<ResidentGpu>();
        Dropped?.Invoke(gpu.Tree);
        gpu.Tree.ForgetAll();
        _stores.Waste += gpu.Rows.Capacity + gpu.Entries.Capacity + gpu.RunSlots.Capacity;
        _freeIndices.Push(gpu.Tree.Index);
        entity.DeleteEntity();
    }

    private Entity Find(ICanvasMount owner)
    {
        Entities found = store.ComponentIndex<ResidentOf, object>()[owner];
        return found.Count > 0 ? found[0] : default;
    }

    /// <summary>The tree is drawn this frame, under this place, tint and clip.</summary>
    public void Drawn(HostResidentTree tree, Transform2D transform, Color modulate, Rect clip, int z, int sequence)
    {
        ref ResidentGpu gpu = ref tree.Gpu.GetComponent<ResidentGpu>();
        gpu.Transform = transform;
        gpu.Modulate = modulate;
        gpu.Clip = clip;
        gpu.Z = z;
        gpu.Sequence = sequence;
        gpu.DrawnFrame = _frame;
    }

    /// <summary>The instances this frame's trees resolve into, after the CPU's.</summary>
    public int Instances => _trees.Each(new CountInstances(_frame)).Total;

    /// <summary>
    /// Before the jobs build: each drawn tree's changed recordings into the pool (all of them
    /// after the pool starts again), and its layout worked out again if a size or texture set moved.
    /// </summary>
    public void Prepare(PrimitivePool pool) => _trees.Each(new PrepareTrees(_frame, pool));

    /// <summary>
    /// Hands the canvas stack each drawn tree's changed rows (a column at a time), its entries and run slots when its layout
    /// or range moved, and this frame's pieces and mounts; sets the counts its passes run over.
    /// </summary>
    public void Send(CanvasMaterial canvasStack, int cpuInstances)
    {
        // Mostly waste: every tree takes a fresh range and sends everything again.
        uint taken = _stores.Rows + _stores.Entries + _stores.RunSlots;
        if (_stores.Waste > WasteFloor && _stores.Waste * 2 > taken)
        {
            _stores = default;
            _trees.Each(new ForgetRanges());
        }

        HostLists lists = canvasStack.Lists;
        _pieces.Clear();
        _mounts.Clear();
        CollectionsMarshal.SetCount(_mounts, (int)_nextIndex);
        CollectionsMarshal.AsSpan(_mounts).Clear();
        var send = new SendTrees(_frame, lists, (uint)cpuInstances, _pieces, _mounts, _rowLists, _stores);
        send = _trees.Each(send);
        _stores = send.Stores;

        foreach (string column in _rowLists)
            lists.Size(column, (int)_stores.Rows);
        lists.Size("entries", (int)_stores.Entries);
        lists.Size("runSlots", (int)_stores.RunSlots);
        Set(lists, "pieces", CollectionsMarshal.AsSpan(_pieces));
        Set(lists, "trees", CollectionsMarshal.AsSpan(_mounts));
        canvasStack.Set("resolveCount", cpuInstances + (int)_stores.Entries);
        canvasStack.Set("rowCount", (int)_stores.Rows);
        canvasStack.Set("rowLevels", (int)send.Levels);
        _levelParents.Send(canvasStack, lists, _trees, _frame, send.Levels, _stores.Rows);
        canvasStack.Set("hitFrame", (uint)_frame);
        canvasStack.Set("treeCount", _mounts.Count);
    }

    /// <summary>Hands each tree what the pointer was over when the GPU last tested it (read back a few frames late).</summary>
    private void Hits(CanvasMaterial canvasStack)
    {
        bool reported = canvasStack.Reports.TryGet<HitRow>("hits", out ReadOnlySpan<HitRow> rows);
        if (reported)
            rows[..Math.Min(rows.Length, _hitRows.Length)].CopyTo(_hitRows);

        _trees.Each(new TakeHits(_hitRows, reported, _frame));
        if (reported && canvasStack.Reports.TryGetBytes("laidBoxes", out byte[] boxes) &&
            canvasStack.Reports.TryGetBytes("laidPositions", out byte[] places) && canvasStack.Reports.TryGetBytes("pointerIns", out byte[] pointers))
            _trees.Each(new TakeLaid(_hitRows, boxes, places, pointers));
    }

    /// <summary>Hands each tree its rows as laid out (and pointed at) in the frame its hit row was tested in, when it was drawn then.</summary>
    private readonly struct TakeLaid(HitRow[] rows, byte[] boxes, byte[] places, byte[] pointers) : IEach<ResidentGpu>
    {
        public void Execute(ref ResidentGpu gpu)
        {
            HostResidentTree tree = gpu.Tree;
            if (tree.Index >= rows.Length || !tree.Sent.Find(rows[tree.Index].Frame, out Vector2 tested))
                return;
            tree.Laid.Take(MemoryMarshal.Cast<byte, Vector4>(boxes), MemoryMarshal.Cast<byte, Vector2>(places),
                MemoryMarshal.Cast<byte, ResidentPointer>(pointers), tested, gpu.Rows.Base, tree.SlotCount, rows[tree.Index].Frame);
        }
    }

    private readonly struct TakeHits(HitRow[] rows, bool reported, long frame) : IEach<ResidentGpu>
    {
        public void Execute(ref ResidentGpu gpu)
        {
            HostResidentTree tree = gpu.Tree;
            tree.Frame = frame;
            if (!reported || tree.Index >= rows.Length || !tree.Sent.Find(rows[tree.Index].Frame, out Vector2 tested))
                return;

            // A row given out again since the frame tested is no answer.
            // hits.slang packs ((rank + 1) << 16) | slot into Rank so no second naming pass is needed.
            HitRow row = rows[tree.Index];
            uint rank = row.Rank >> 16;
            int slot = (int)(row.Rank & 0xFFFF);
            bool held = rank > 0 && tree.HeldSince(slot, row.Frame);
            tree.Hit = new ResidentHit(held ? slot : -1, tested, true);
        }
    }

    /// <summary>The canvas stack's lists with a row per resident entity: what layout writes, and every tree's columns.</summary>
    private readonly LevelParents _levelParents = new();

    private readonly HashSet<string> _rowLists = ["rowFlags", "worlds", "requested", "laidBoxes", "laidPositions", "pointerIns"];

    /// <summary>A list's data set whole, and its length to match.</summary>
    private static void Set<T>(HostLists lists, string name, ReadOnlySpan<T> data) where T : unmanaged
    {
        lists.Size(name, data.Length);
        lists.Set(name, data);
    }

    /// <summary>A range with room for <paramref name="needed"/>, at the store's end when it has too little; true when it moved.</summary>
    private static bool Fit(ref StoreRange range, int needed, ref uint end, ref uint waste)
    {
        if (needed <= range.Capacity && range.Capacity > 0)
            return false;
        waste += range.Capacity;
        range.Capacity = BitOperations.RoundUpToPowerOf2((uint)Math.Max(needed, 16));
        range.Base = end;
        end += range.Capacity;
        return true;
    }

    private struct CountInstances(long frame) : IEach<ResidentGpu>
    {
        public int Total;

        public void Execute(ref ResidentGpu gpu)
        {
            if (gpu.DrawnFrame == frame)
                Total += gpu.Tree.Entries.Count;
        }
    }

    private struct ForgetRanges : IEach<ResidentGpu>
    {
        public void Execute(ref ResidentGpu gpu)
        {
            gpu.Rows = default;
            gpu.Entries = default;
            gpu.RunSlots = default;
        }
    }

    private readonly struct PrepareTrees(long frame, PrimitivePool pool) : IEach<ResidentGpu>
    {
        public void Execute(ref ResidentGpu gpu)
        {
            if (gpu.DrawnFrame != frame)
                return;

            HostResidentTree tree = gpu.Tree;
            if (tree.PoolEpoch != pool.Epoch)
            {
                tree.PoolEpoch = pool.Epoch;
                tree.Recorded.Clear();
                for (int slot = 0; slot < tree.SlotCount; slot++)
                    tree.Recorded.Add(slot);
            }

            foreach (int slot in tree.Recorded)
            {
                if (tree.ItemAt(slot) is not { } item)
                    continue;

                pool.Send(item);
                tree.Placed(slot);
            }

            tree.Recorded.Clear();
            if (tree.LayoutDirty)
                tree.Layout();
        }
    }

    private struct SendTrees(long frame, HostLists lists, uint instanceBase, List<Piece> pieces, List<Mount> mounts,
        HashSet<string> rowLists, Stores stores) : IEach<ResidentGpu>
    {
        public Stores Stores = stores;

        /// <summary>The most tree levels of any tree drawn: the rounds a system running down the tree takes.</summary>
        public uint Levels;

        public void Execute(ref ResidentGpu gpu)
        {
            if (gpu.DrawnFrame != frame)
                return;

            HostResidentTree tree = gpu.Tree;
            Levels = Math.Max(Levels, tree.Shape.Levels);
            gpu.InstanceBase = instanceBase;
            instanceBase += (uint)tree.Entries.Count;

            // A new row range starts empty: every column goes up whole.
            bool rowsMoved = Fit(ref gpu.Rows, tree.SlotCount, ref Stores.Rows, ref Stores.Waste);
            if (rowsMoved)
                tree.Laid.RangeMovedAt = frame;
            tree.WriteItems();
            tree.Rows.Send(lists, gpu.Rows.Base, tree.SlotCount, rowsMoved);
            IReadOnlyList<IResidentColumn> columns = tree.Rows.Columns;
            for (int i = 0; i < columns.Count; i++)
                rowLists.Add(columns[i].Name);

            bool entriesMoved = Fit(ref gpu.Entries, tree.Entries.Count, ref Stores.Entries, ref Stores.Waste);
            bool slotsMoved = Fit(ref gpu.RunSlots, tree.RunSlots.Count, ref Stores.RunSlots, ref Stores.Waste);
            if (tree.LayoutChanged || entriesMoved || slotsMoved)
            {
                tree.LayoutChanged = false;
                lists.Write("entries", (int)gpu.Entries.Base, CollectionsMarshal.AsSpan(tree.Entries));
                lists.Write("runSlots", (int)gpu.RunSlots.Base, CollectionsMarshal.AsSpan(tree.RunSlots));
            }

            gpu.PieceBase = (uint)pieces.Count;
            foreach (ResidentPiece piece in tree.Pieces)
                pieces.Add(new Piece { OutBase = piece.OutBase, DepthBase = piece.DepthBase, OpaqueBase = piece.OpaqueBase });

            tree.Sent.Remember((uint)frame, tree.Pointer);
            Transform2D t = gpu.Transform;
            Color m = gpu.Modulate;
            Rect c = gpu.Clip;
            mounts[(int)tree.Index] = new Mount
            {
                Basis = new Vector4(t.X.X, t.X.Y, t.Y.X, t.Y.Y),
                Origin = new Vector4(t.Origin.X, t.Origin.Y, tree.Pointer.X, tree.Pointer.Y),
                Tint = new Vector4(m.R, m.G, m.B, m.A),
                Clip = new Vector4(c.X, c.Y, c.X + c.W, c.Y + c.H),
                NodeBase = gpu.Rows.Base,
                EntryBase = gpu.Entries.Base,
                EntryCount = (uint)tree.Entries.Count,
                InstanceBase = gpu.InstanceBase,
                PieceBase = gpu.PieceBase,
                RunSlotBase = gpu.RunSlots.Base,
                Drawn = 1,
                Slots = (uint)tree.SlotCount,
                Presses = tree.Presses,
            };
        }
    }
}
