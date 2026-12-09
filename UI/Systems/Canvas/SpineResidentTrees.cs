using System;
using System.Collections.Generic;
using Xanadu.GpuBridge;

namespace Xanadu.Ui.Systems.Canvas;

/// <summary>
/// The UI trees of one GPU world (Docs/xslang/spine.md §8.6): each a block of <see cref="TreeIds"/> mirrored ids, tree
/// <c>i</c> from <c>i × TreeIds</c>. An inbox holds one frame's rows for every tree, so they are flushed together. A tree
/// let go of is kept: its rows leave with the next flush, and the next mount to ask takes it up.
/// </summary>
public sealed class SpineResidentTrees(IGpuBridge bridge)
{
    /// <summary>The most trees a world holds: the CPU's ids (<c>SpineIr.DefaultCpuEntities</c>) split evenly.</summary>
    public const int MostTrees = 4;

    /// <summary>Rows a tree holds: its block of mirrored ids.</summary>
    public const int TreeIds = 8192;

    private readonly List<SpineResidentTree> _trees = [];
    private readonly List<bool> _held = [];
    private readonly List<SpineUiRowUpdate> _rows = [];

    /// <summary>How many trees the world has had: the mounts it reads.</summary>
    public int Count => _trees.Count;

    /// <summary>A tree for a new mount: one let go of, or a new block.</summary>
    public SpineResidentTree Take()
    {
        int index = _held.IndexOf(false);
        if (index < 0)
        {
            if (_trees.Count == MostTrees)
                throw new InvalidOperationException($"A GPU world holds {MostTrees} UI trees (SpineResidentTrees.MostTrees), and a mount asked for one more.");
            index = _trees.Count;
            _trees.Add(new SpineResidentTree(bridge, (uint)index, (uint)(index * TreeIds), TreeIds));
            _held.Add(false);
        }

        _held[index] = true;
        return _trees[index];
    }

    /// <summary>Lets go of <paramref name="tree"/>: every row is given back.</summary>
    public void Release(SpineResidentTree tree)
    {
        int index = (int)tree.TreeIndex;
        for (int slot = 0; slot < tree.SlotCount; slot++)
            tree.Remove(slot);
        tree.Unwatch();
        _held[index] = false;
    }

    /// <summary>Stages every tree's moved and given-back rows and every mount for the world's next frame.</summary>
    public void Flush(long frame)
    {
        if (_trees.Count == 0)
            return;

        _rows.Clear();
        Span<SpineUiTreeMount> mounts = bridge.WriteInbox(SpineCanvasBridge.UiTrees, _trees.Count);
        for (int i = 0; i < _trees.Count; i++)
        {
            SpineResidentTree tree = _trees[i];
            mounts[i] = tree.Flush(frame, _rows, _held[i]);
            int end = (int)tree.EntityOf(tree.SlotCount);
            if (bridge.CpuEntities < end)
                bridge.CpuEntities = end;
        }

        if (_rows.Count > 0)
            _rows.CopyTo(bridge.WriteInbox(SpineCanvasBridge.UiRows, _rows.Count));
        bridge.SetScalar("uiHitFrame", (uint)frame);
    }
}
