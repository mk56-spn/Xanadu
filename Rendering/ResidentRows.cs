using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering;

/// <summary>A row's canvas item, as the canvas stack's <c>Item</c>: its own place, tint and cut, and its pool range.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuItem
{
    public Vector4 Basis, Origin, Tint, Clip;
    public uint PoolStart, Count, Unused0, Unused1;
}

/// <summary>
/// A resident tree's rows on the GPU, a column per component (Docs/render-graph.md "UI layout and hits on the GPU"):
/// what the host owns (its parent, item, tags, paint, rank in paint order, tree) and the columns the mount mirrors its
/// components into (<see cref="ResidentColumns"/>), made when it first asks. The canvas stack's systems read them;
/// only the rows that changed go up.
/// </summary>
internal sealed class ResidentRows
{
    public const uint NoParent = 0xFFFFFFFF;

    public readonly ResidentColumn<uint> Parents = new("parents", NoParent);
    /// <summary>Tags, a column each (1 on): drawing nothing, and cut to its item's own rect.</summary>
    public readonly ResidentColumn<uint> Hidden = new("hidden", 1);
    public readonly ResidentColumn<uint> ItemClips = new("itemClips");

    /// <summary>How deep in its tree: 0 under the mount. Systems that run down the tree go a level at a time.</summary>
    public readonly ResidentColumn<uint> Depths = new("depths");

    /// <summary>
    /// Its children as a range of <see cref="ChildOrder"/>: where they start and how many. Every parent's children sit
    /// back to back there, in their order, so a system reads them without chasing one link after another.
    /// </summary>
    public readonly ResidentColumn<uint> ChildStarts = new("childStarts");
    public readonly ResidentColumn<uint> ChildCounts = new("childCounts");

    /// <summary>Not a row's own: every parent's children, back to back (rows of its tree).</summary>
    public readonly ResidentColumn<uint> ChildOrder = new("childOrder");
    public readonly ResidentColumn<GpuItem> Items = new("items");
    public readonly ResidentColumn<GpuPaint> Paints = new("rowPaints", GpuPaint.Rest);
    public readonly ResidentColumn<uint> Ranks = new("ranks");
    public readonly ResidentColumn<uint> Owners = new("owners");

    private readonly List<IResidentColumn> _columns;
    private readonly Dictionary<string, IResidentColumn> _mirrored = [];
    private int _size;

    public ResidentRows() => _columns = [Parents, Hidden, ItemClips, Depths, ChildStarts, ChildCounts, ChildOrder, Items, Paints, Ranks, Owners];

    /// <summary>Every column, the mirrored ones included.</summary>
    public IReadOnlyList<IResidentColumn> Columns => _columns;

    /// <summary>The mirrored column <paramref name="name"/>, made (every row at <paramref name="rest"/>) on first asking.</summary>
    public ResidentColumn<T> Column<T>(string name, T rest) where T : unmanaged
    {
        if (_mirrored.TryGetValue(name, out IResidentColumn? had))
            return (ResidentColumn<T>)had;

        var column = new ResidentColumn<T>(name, rest);
        column.Grow(_size);
        _mirrored[name] = column;
        _columns.Add(column);
        return column;
    }

    /// <summary>A mirrored column's value at <paramref name="row"/>; <paramref name="rest"/> when the mount never made it.</summary>
    public T Get<T>(string name, int row, T rest) where T : unmanaged =>
        _mirrored.TryGetValue(name, out IResidentColumn? column) ? ((ResidentColumn<T>)column)[row] : rest;

    /// <summary>Rows whose item record is built again from their item when the frame sends.</summary>
    private readonly List<int> _items = [];
    private bool[] _itemMarked = [];

    public void Grow(int size)
    {
        _size = Math.Max(_size, size);
        foreach (IResidentColumn column in _columns)
            column.Grow(size);
        if (_itemMarked.Length < size)
            Array.Resize(ref _itemMarked, size);
    }

    /// <summary>A row as <see cref="IResidentTree.Add"/> leaves it, owned by tree <paramref name="tree"/>: every column at rest.</summary>
    public void Reset(int row, uint tree)
    {
        foreach (IResidentColumn column in _columns)
            column.Reset(row);
        Owners.Set(row, tree);
        TouchItem(row);
    }

    private static void Tag(ResidentColumn<uint> tag, int row, bool on)
    {
        if (tag[row] != (on ? 1u : 0u))
            tag.Set(row, on ? 1u : 0u);
    }

    /// <summary>The row's item changed (or went): its record is built again when the frame sends.</summary>
    public void TouchItem(int row)
    {
        if (_itemMarked[row])
            return;
        _itemMarked[row] = true;
        _items.Add(row);
    }

    /// <summary>Builds the touched rows' item records from <paramref name="itemAt"/>, with the tags an item gives.</summary>
    public void WriteItems(Func<int, CanvasItem?> itemAt)
    {
        foreach (int row in _items)
        {
            _itemMarked[row] = false;
            CanvasItem? item = itemAt(row);
            Tag(Hidden, row, item is not { Visible: true });
            Tag(ItemClips, row, item is { Clip: true, UseCustomRect: true });
            if (item is null)
            {
                Items.Set(row, default);
                continue;
            }

            Transform2D t = item.Transform;
            Color tint = item.Modulate * item.SelfModulate;
            Items.Set(row, new GpuItem
            {
                Basis = new Vector4(t.X.X, t.X.Y, t.Y.X, t.Y.Y),
                Origin = new Vector4(t.Origin.X, t.Origin.Y, 0, 0),
                Tint = new Vector4(tint.R, tint.G, tint.B, tint.A),
                Clip = new Vector4(item.CustomRect.Position.X, item.CustomRect.Position.Y, item.CustomRect.End.X, item.CustomRect.End.Y),
                PoolStart = (uint)Math.Max(0, item.PoolStart),
                Count = (uint)item.Primitives.Count,
            });
        }

        _items.Clear();
    }

    /// <summary>Every column's changed rows into the stack's lists from <paramref name="first"/>; all of them when the range moved.</summary>
    public void Send(HostLists lists, uint first, int rows, bool whole)
    {
        foreach (IResidentColumn column in _columns)
            column.Send(lists, first, rows, whole);
    }
}
