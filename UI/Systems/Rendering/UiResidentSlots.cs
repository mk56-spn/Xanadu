using Friflo.Engine.ECS;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Rendering;

/// <summary>
/// The resident tree's slot table: which entity holds each row, the item it was made for and the restructure it was
/// last seen in, and per component the value last sent (Docs/render-graph.md "UI layout and hits on the GPU"), so each
/// goes up only when it moves. By entity id: its row, and the origin last sent (flat arrays, so the position scan of a
/// quiet frame reads two of them).
/// </summary>
internal sealed class UiResidentSlots
{
    /// <summary>Each entity's row, by entity id; -1 for none.</summary>
    public int[] SlotOf = [];

    /// <summary>The origin last sent for each entity, by entity id (NaN for none).</summary>
    public Vector2[] OriginOf = [];

    public Entity[] EntityOf = [];
    public Handle[] ItemOf = [];
    public int[] Seen = [];

    private int[] _parent = [];
    private Transform2D[] _place = [];
    private float[] _fade = [];
    private Rect2?[] _cut = [];
    private Rect2?[] _hitBox = [];

    /// <summary>The paint last sent, by row: the next one starts from it (hover and press start times).</summary>
    public ResidentPaint[] Paint = [];

    public int Of(int id) => id < SlotOf.Length ? SlotOf[id] : -1;

    /// <summary>A new row for <paramref name="entity"/>; its components start as <see cref="IResidentTree.Add"/> leaves them.</summary>
    public int Take(IResidentTree tree, Entity entity, Handle item)
    {
        int slot = tree.Add(item);
        Grow(slot);
        _parent[slot] = ResidentTree.NoParent;
        _place[slot] = Transform2D.Identity;
        _fade[slot] = 1f;
        _cut[slot] = null;
        _hitBox[slot] = null;
        Paint[slot] = ResidentPaint.Rest(0);
        Grow(ref SlotOf, entity.Id + 1, -1);
        SlotOf[entity.Id] = slot;
        EntityOf[slot] = entity;
        ItemOf[slot] = item;
        Grow(ref OriginOf, entity.Id + 1, new Vector2(float.NaN));
        OriginOf[entity.Id] = Vector2.Zero;
        return slot;
    }

    public void Drop(IResidentTree tree, int slot)
    {
        Entity entity = EntityOf[slot];
        if (entity.Id < SlotOf.Length && SlotOf[entity.Id] == slot)
            SlotOf[entity.Id] = -1;
        if (entity.Id < OriginOf.Length)
            OriginOf[entity.Id] = new Vector2(float.NaN);
        EntityOf[slot] = default;
        ItemOf[slot] = default;
        Seen[slot] = 0;
        tree.Remove(slot);
    }

    // ---- One send per component: only a value that moved goes up -------------------------

    public void SendParent(IResidentTree tree, int slot, int parent)
    {
        if (_parent[slot] == parent)
            return;
        _parent[slot] = parent;
        tree.SetParent(slot, parent);
    }

    public void SendPlace(IResidentTree tree, int slot, in Transform2D local)
    {
        if (_place[slot] == local)
            return;
        _place[slot] = local;
        tree.SetPlace(slot, local);
        if (EntityOf[slot] is { IsNull: false } entity && entity.Id < OriginOf.Length)
            OriginOf[entity.Id] = local.Origin;
    }

    public void SendFade(IResidentTree tree, int slot, float opacity)
    {
        if (_fade[slot] == opacity)
            return;
        _fade[slot] = opacity;
        tree.SetFade(slot, opacity);
    }

    public void SendCut(IResidentTree tree, int slot, Rect2? cut)
    {
        if (_cut[slot] == cut)
            return;
        _cut[slot] = cut;
        tree.SetCut(slot, cut);
    }

    public void SendPaint(IResidentTree tree, int slot, in ResidentPaint paint)
    {
        if (Paint[slot] == paint)
            return;
        Paint[slot] = paint;
        tree.SetPaint(slot, paint);
    }

    public void SendHitBox(IResidentTree tree, int slot, Rect2? box)
    {
        if (_hitBox[slot] == box)
            return;
        _hitBox[slot] = box;
        tree.SetHitBox(slot, box);
    }

    /// <summary>Whether the row's entity takes the pointer, as last sent.</summary>
    public bool TakesInput(int slot) => _hitBox[slot] is not null;

    private void Grow(int slot)
    {
        int size = slot + 1;
        Grow(ref EntityOf, size, default);
        Grow(ref ItemOf, size, default);
        Grow(ref Seen, size, 0);
        Grow(ref _parent, size, ResidentTree.NoParent);
        Grow(ref _place, size, Transform2D.Identity);
        Grow(ref _fade, size, 1f);
        Grow(ref _cut, size, null);
        Grow(ref _hitBox, size, null);
        Grow(ref Paint, size, default);
    }

    private static void Grow<T>(ref T[] array, int size, T fill)
    {
        if (array.Length >= size)
            return;

        int old = array.Length;
        Array.Resize(ref array, Math.Max(size, old * 2));
        array.AsSpan(old).Fill(fill);
    }
}
