using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering;

/// <summary>A row's place in its parent's space, as the canvas stack's <c>Place</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuPlace
{
    public Vector4 Basis, Origin;

    public static GpuPlace Of(in Transform2D t) => new()
    {
        Basis = new Vector4(t.X.X, t.X.Y, t.Y.X, t.Y.Y),
        Origin = new Vector4(t.Origin.X, t.Origin.Y, 0, 0),
    };

    public readonly Transform2D Transform =>
        new(new Vector2(Basis.X, Basis.Y), new Vector2(Basis.Z, Basis.W), new Vector2(Origin.X, Origin.Y));
}

/// <summary>A row's canvas item, as the canvas stack's <c>Item</c>: its own place, tint and cut, and its pool range.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuItem
{
    public Vector4 Basis, Origin, Tint, Clip;
    public uint PoolStart, Count, Unused0, Unused1;
}

/// <summary>
/// A resident tree's rows on the GPU, a column per component (Docs/render-graph.md "UI layout and hits on the GPU"):
/// what the mount set (parent, place, fade, cut, paint, hit box) and what the host adds (its item, its tags, its rank
/// in paint order, its tree). The canvas stack's systems read them; only the rows that changed go up.
/// </summary>
internal sealed class ResidentRows
{
    public const uint NoParent = 0xFFFFFFFF;
    public const uint Clips = 1, ItemClips = 2, Hidden = 4, TakesInput = 8;

    public readonly ResidentColumn<uint> Parents = new("parents");
    public readonly ResidentColumn<GpuPlace> Places = new("places");
    public readonly ResidentColumn<float> Fades = new("fades");
    public readonly ResidentColumn<Vector4> Cuts = new("cuts");
    public readonly ResidentColumn<uint> Tags = new("rowTags");
    public readonly ResidentColumn<GpuItem> Items = new("items");
    public readonly ResidentColumn<GpuPaint> Paints = new("rowPaints");
    public readonly ResidentColumn<Vector4> HitBoxes = new("hitBoxes");
    public readonly ResidentColumn<uint> Ranks = new("ranks");
    public readonly ResidentColumn<uint> Owners = new("owners");

    /// <summary>Rows whose item record is built again from their item when the frame sends.</summary>
    private readonly List<int> _items = [];
    private bool[] _itemMarked = [];

    public void Grow(int size)
    {
        Parents.Grow(size);
        Places.Grow(size);
        Fades.Grow(size);
        Cuts.Grow(size);
        Tags.Grow(size);
        Items.Grow(size);
        Paints.Grow(size);
        HitBoxes.Grow(size);
        Ranks.Grow(size);
        Owners.Grow(size);
        if (_itemMarked.Length < size)
            Array.Resize(ref _itemMarked, size);
    }

    /// <summary>A row as <see cref="IResidentTree.Add"/> leaves it, owned by tree <paramref name="tree"/>.</summary>
    public void Reset(int row, uint tree)
    {
        Parents.Set(row, NoParent);
        Places.Set(row, GpuPlace.Of(Transform2D.Identity));
        Fades.Set(row, 1f);
        Cuts.Set(row, default);
        Tags.Set(row, Hidden);
        Paints.Set(row, GpuPaint.Rest);
        HitBoxes.Set(row, default);
        Owners.Set(row, tree);
        TouchItem(row);
    }

    public void SetCut(int row, Rect2? cut)
    {
        Cuts.Set(row, cut is { } c ? new Vector4(c.Position.X, c.Position.Y, c.End.X, c.End.Y) : default);
        Tag(row, Clips, cut is not null);
    }

    public void SetHitBox(int row, Rect2? box)
    {
        HitBoxes.Set(row, box is { } b ? new Vector4(b.Position.X, b.Position.Y, b.End.X, b.End.Y) : default);
        Tag(row, TakesInput, box is not null);
    }

    private void Tag(int row, uint tag, bool on)
    {
        uint tags = on ? Tags[row] | tag : Tags[row] & ~tag;
        if (tags != Tags[row])
            Tags.Set(row, tags);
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
            Tag(row, Hidden, item is not { Visible: true });
            Tag(row, ItemClips, item is { Clip: true, UseCustomRect: true });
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
        Parents.Send(lists, first, rows, whole);
        Places.Send(lists, first, rows, whole);
        Fades.Send(lists, first, rows, whole);
        Cuts.Send(lists, first, rows, whole);
        Tags.Send(lists, first, rows, whole);
        Items.Send(lists, first, rows, whole);
        Paints.Send(lists, first, rows, whole);
        HitBoxes.Send(lists, first, rows, whole);
        Ranks.Send(lists, first, rows, whole);
        Owners.Send(lists, first, rows, whole);
    }
}
