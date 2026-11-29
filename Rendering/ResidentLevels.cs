using System.Collections.Generic;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering;

/// <summary>
/// A resident tree's shape by level, worked out when its order changes (Docs/render-graph.md "Layout on the GPU"):
/// each row's depth; each parent's children as a range of <see cref="ResidentRows.ChildOrder"/>; the rows with
/// children at each level, so layout runs a thread for each of those only; and the rows under no other.
/// </summary>
internal sealed class ResidentLevels
{
    private int[] _filled = [];
    private readonly List<int> _parents = [];
    private readonly List<int> _levelStarts = [];
    private readonly List<int> _tops = [];

    /// <summary>The rows under no other.</summary>
    public ReadOnlySpan<int> Tops => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_tops);

    /// <summary>The most levels any row sits at, plus one: how many rounds a system walking the tree takes.</summary>
    public uint Levels { get; private set; }

    /// <summary>The rows with children at level <paramref name="level"/>.</summary>
    public ReadOnlySpan<int> ParentsAt(int level) =>
        level + 1 < _levelStarts.Count
            ? System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_parents)[_levelStarts[level].._levelStarts[level + 1]]
            : [];

    /// <summary><paramref name="order"/> is walk order: a parent before its subtree, siblings in their order.</summary>
    public void Build(ReadOnlySpan<int> order, ResidentRows rows, int slotCount)
    {
        if (_filled.Length < slotCount)
            _filled = new int[Math.Max(slotCount, _filled.Length * 2)];
        foreach (int slot in order)
            _filled[slot] = 0;

        uint levels = 0;
        foreach (int slot in order)
        {
            uint parent = rows.Parents[slot];
            uint depth = parent == ResidentRows.NoParent ? 0 : rows.Depths[(int)parent] + 1;
            Change(rows.Depths, slot, depth);
            levels = Math.Max(levels, depth + 1);
            if (parent != ResidentRows.NoParent)
                _filled[(int)parent]++;
        }

        Levels = levels;
        _tops.Clear();
        foreach (int slot in order)
        {
            if (rows.Parents[slot] == ResidentRows.NoParent)
                _tops.Add(slot);
        }

        // Each parent's children get a range, parents in walk order; then the children fill them in theirs.
        uint start = 0;
        foreach (int slot in order)
        {
            Change(rows.ChildStarts, slot, start);
            Change(rows.ChildCounts, slot, (uint)_filled[slot]);
            start += (uint)_filled[slot];
            _filled[slot] = 0;
        }

        foreach (int slot in order)
        {
            uint parent = rows.Parents[slot];
            if (parent != ResidentRows.NoParent)
                Change(rows.ChildOrder, (int)rows.ChildStarts[(int)parent] + _filled[(int)parent]++, (uint)slot);
        }

        // The rows with children, level by level.
        _parents.Clear();
        _levelStarts.Clear();
        for (uint level = 0; level < levels; level++)
        {
            _levelStarts.Add(_parents.Count);
            foreach (int slot in order)
            {
                if (rows.Depths[slot] == level && rows.ChildCounts[slot] > 0)
                    _parents.Add(slot);
            }
        }

        _levelStarts.Add(_parents.Count);
    }

    private static void Change(ResidentColumn<uint> column, int row, uint value)
    {
        if (column[row] != value)
            column.Set(row, value);
    }
}
