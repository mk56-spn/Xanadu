using System.Collections.Generic;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Kept;

/// <summary>
/// Every drawn tree's rows with children, level by level, as the canvas stack's <c>levelParents</c> (each a
/// <c>uint4(row, first, orderStart, childCount)</c> so layout reads a parent's row and child range in one load)
/// then one level more holding the rows under no other, with <c>levelStarts</c> (where each level's begin, then the
/// end): what layout walks (layout.slang). Also reports the counts that pick the shared-memory fast path.
/// </summary>
internal sealed class LevelParents
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ParentEntry
    {
        public uint Row, First, OrderStart, Count;
    }

    private readonly List<ParentEntry> _parents = [];
    private readonly List<uint> _starts = [];

    public void Send(CanvasMaterial canvasStack, HostLists lists, ArchetypeQuery<ResidentGpu> trees, long frame, uint levels)
    {
        _parents.Clear();
        _starts.Clear();
        uint maxChildren = 0, maxLevelParents = 0, fitLevelsMask = 0;
        bool hasGrids = false;
        for (int level = 0; level < levels; level++)
        {
            int levelStart = _parents.Count;
            _starts.Add((uint)levelStart);
            Gather gather = trees.Each(new Gather(level, levelStart, frame, _parents));
            maxChildren = Math.Max(maxChildren, gather.MaxChildren);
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
        canvasStack.Set("parentCount", count);
        canvasStack.Set("maxChildren", (int)maxChildren);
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

    private struct Gather(int level, int levelStart, long frame, List<ParentEntry> into) : IEach<ResidentGpu>
    {
        public uint MaxChildren;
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
                if (count > MaxChildren)
                    MaxChildren = count;
                uint flags = rows.Get<ResidentContainer>(ResidentColumns.Containers, slot, default).Flags;
                if (!HasGrids && (flags & ResidentContainer.Grid) != 0)
                    HasGrids = true;
                if (!HasFits && (flags & ResidentContainer.IsContainer) != 0 && (flags & (ResidentContainer.AutoWidth | ResidentContainer.AutoHeight)) != 0)
                    HasFits = true;
                uint localIdx = (uint)(into.Count - levelStart);
                into.Add(new ParentEntry
                {
                    Row = first + (uint)slot,
                    First = first,
                    OrderStart = first + rows.ChildStarts[slot],
                    Count = count | ((localIdx + 1) << 20),
                });
            }
        }
    }
}
