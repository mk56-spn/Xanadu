using System.Collections.Generic;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Kept;

/// <summary>
/// Every drawn tree's rows with children, level by level, as the canvas stack's <c>levelParents</c> (each its row,
/// first row, orderStart and child count, then its container packed as layout.slang's packContainer, so layout reads
/// a parent's child range and how it stacks them in one load)
/// then one level more holding the rows under no other, with <c>levelStarts</c> (where each level's begin, then the
/// end): what layout walks (layout.slang). For every place in <c>childOrder</c>, <c>childEntries</c> names the entry
/// its child hangs under (entry + 1, and its level above bit 16; 0 for a place no parent uses), so the fast path's
/// children find their parents without searching. Also reports the counts that pick the shared-memory fast path.
/// </summary>
internal sealed class LevelParents
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ParentEntry
    {
        public uint Row, First, OrderStart, Count;
        public float Padding, Spacing, Skew;
        public uint Bits;
    }

    private readonly List<ParentEntry> _parents = [];
    private readonly List<uint> _starts = [];
    private readonly List<uint> _childEntries = [];

    public void Send(CanvasMaterial canvasStack, HostLists lists, ArchetypeQuery<ResidentGpu> trees, long frame, uint levels, uint rows)
    {
        _parents.Clear();
        _starts.Clear();
        CollectionsMarshal.SetCount(_childEntries, (int)Math.Max(rows, 1));
        CollectionsMarshal.AsSpan(_childEntries).Clear();
        uint maxLevelParents = 0, fitLevelsMask = 0;
        bool hasGrids = false;
        for (int level = 0; level < levels; level++)
        {
            int levelStart = _parents.Count;
            _starts.Add((uint)levelStart);
            Gather gather = trees.Each(new Gather(level, levelStart, frame, _parents, _childEntries));
            maxLevelParents = Math.Max(maxLevelParents, (uint)(_parents.Count - levelStart));
            hasGrids |= gather.HasGrids;
            if (gather.HasFits && level < 32)
                fitLevelsMask |= 1u << level;
        }

        // One level more: the rows under no other.
        _starts.Add((uint)_parents.Count);
        trees.Each(new GatherTops(frame, _parents));
        _starts.Add((uint)_parents.Count);
        int count = _parents.Count;
        if (_parents.Count == 0)
            _parents.Add(default);
        Set(lists, "levelParents", CollectionsMarshal.AsSpan(_parents));
        Set(lists, "levelStarts", CollectionsMarshal.AsSpan(_starts));
        Set(lists, "childEntries", CollectionsMarshal.AsSpan(_childEntries));
        canvasStack.Set("parentCount", count);
        canvasStack.Set("maxLevelParents", (int)maxLevelParents);
        canvasStack.Set("hasGrids", hasGrids ? 1 : 0);
        canvasStack.Set("fitLevelsMask", (int)fitLevelsMask);
    }

    private static void Set<T>(HostLists lists, string name, ReadOnlySpan<T> data) where T : unmanaged
    {
        lists.Size(name, data.Length);
        lists.Set(name, data);
    }

    private readonly struct GatherTops(long frame, List<ParentEntry> into) : IEach<ResidentGpu>
    {
        public void Execute(ref ResidentGpu gpu)
        {
            if (gpu.DrawnFrame != frame)
                return;
            uint first = gpu.Rows.Base;
            foreach (int slot in gpu.Tree.Shape.Tops)
                into.Add(new ParentEntry { Row = first + (uint)slot, First = first });
        }
    }

    private struct Gather(int level, int levelStart, long frame, List<ParentEntry> into, List<uint> childEntries) : IEach<ResidentGpu>
    {
        public bool HasGrids;
        public bool HasFits;

        public void Execute(ref ResidentGpu gpu)
        {
            if (gpu.DrawnFrame != frame)
                return;
            uint first = gpu.Rows.Base;
            ResidentRows rows = gpu.Tree.Rows;
            foreach (int slot in gpu.Tree.Shape.ParentsAt(level))
            {
                uint count = rows.ChildCounts[slot];
                ResidentContainer container = rows.Get<ResidentContainer>(ResidentColumns.Containers, slot, default);
                uint flags = container.Flags;
                if (!HasGrids && (flags & ResidentContainer.Grid) != 0)
                    HasGrids = true;
                if (!HasFits && (flags & ResidentContainer.IsContainer) != 0 && (flags & (ResidentContainer.AutoWidth | ResidentContainer.AutoHeight)) != 0)
                    HasFits = true;
                uint localIdx = (uint)(into.Count - levelStart);
                uint orderStart = first + rows.ChildStarts[slot];
                uint mark = (uint)(into.Count + 1) | ((uint)level << 16);
                Span<uint> places = CollectionsMarshal.AsSpan(childEntries);
                for (uint j = 0; j < count && orderStart + j < places.Length; j++)
                    places[(int)(orderStart + j)] = mark;
                into.Add(new ParentEntry
                {
                    Row = first + (uint)slot,
                    First = first,
                    OrderStart = orderStart,
                    Count = count | ((localIdx + 1) << 20),
                    Padding = container.Padding,
                    Spacing = container.Spacing,
                    Skew = container.Skew,
                    Bits = (flags & 0xFF) | ((container.Main & 3) << 8) | ((container.Cross & 3) << 10),
                });
            }
        }
    }
}
