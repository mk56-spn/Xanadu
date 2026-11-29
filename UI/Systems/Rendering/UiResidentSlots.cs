using Friflo.Engine.ECS;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Rendering;

/// <summary>
/// The resident tree's slot table: which entity holds each row, the item it was made for and the restructure it was
/// last seen in, and what of a row isn't a mirrored component (<see cref="UiMirror"/>): its parent, its paint and whether
/// it takes the pointer, as last sent, so each goes up only when it moves. By entity id: its row.
/// </summary>
internal sealed class UiResidentSlots
{
    /// <summary>Each entity's row, by entity id; -1 for none.</summary>
    public int[] SlotOf = [];

    public Entity[] EntityOf = [];
    public Handle[] ItemOf = [];
    public int[] Seen = [];

    private int[] _parent = [];
    private bool[] _ignoresLayout = [];
    private uint[] _takesInput = [];
    private ResidentColumn<uint>? _inputs, _ignored;

    /// <summary>The paint last sent, by row: the next one starts from it (hover and press start times).</summary>
    public ResidentPaint[] Paint = [];

    /// <summary>Hears of rows taken and given back, so what it sent for an entity starts over.</summary>
    public UiMirror? Mirror;

    public int Of(int id) => id < SlotOf.Length ? SlotOf[id] : -1;

    public void Bind(IResidentTree tree)
    {
        _inputs = tree.Column(ResidentColumns.TakesInput, 0u);
        _ignored = tree.Column(ResidentColumns.IgnoresLayout, 0u);
    }

    /// <summary>A new row for <paramref name="entity"/>; it starts as <see cref="IResidentTree.Add"/> leaves it.</summary>
    public int Take(IResidentTree tree, Entity entity, Handle item)
    {
        int slot = tree.Add(item);
        Grow(slot);
        _parent[slot] = ResidentTree.NoParent;
        _takesInput[slot] = 0;
        _ignoresLayout[slot] = false;
        Paint[slot] = ResidentPaint.Rest(0);
        Grow(ref SlotOf, entity.Id + 1, -1);
        SlotOf[entity.Id] = slot;
        EntityOf[slot] = entity;
        ItemOf[slot] = item;
        Mirror?.Forget(entity.Id);
        return slot;
    }

    public void Drop(IResidentTree tree, int slot)
    {
        Entity entity = EntityOf[slot];
        if (entity.Id < SlotOf.Length && SlotOf[entity.Id] == slot)
        {
            SlotOf[entity.Id] = -1;
            Mirror?.Forget(entity.Id);
        }

        EntityOf[slot] = default;
        ItemOf[slot] = default;
        Seen[slot] = 0;
        tree.Remove(slot);
    }

    // ---- One send each: only a value that moved goes up -------------------------

    public void SendParent(IResidentTree tree, int slot, int parent)
    {
        if (_parent[slot] == parent)
            return;
        _parent[slot] = parent;
        tree.SetParent(slot, parent);
    }

    public void SendPaint(IResidentTree tree, int slot, in ResidentPaint paint)
    {
        if (Paint[slot] == paint)
            return;
        Paint[slot] = paint;
        tree.SetPaint(slot, paint);
    }

    public void SendTakesInput(int slot, uint takes)
    {
        if (_takesInput[slot] == takes || _inputs is null)
            return;
        _takesInput[slot] = takes;
        _inputs.Set(slot, takes);
    }

    public void SendIgnoresLayout(int slot, bool ignores)
    {
        if (_ignoresLayout[slot] == ignores || _ignored is null)
            return;
        _ignoresLayout[slot] = ignores;
        _ignored.Set(slot, ignores ? 1u : 0u);
    }

    private void Grow(int slot)
    {
        int size = slot + 1;
        Grow(ref EntityOf, size, default);
        Grow(ref ItemOf, size, default);
        Grow(ref Seen, size, 0);
        Grow(ref _parent, size, ResidentTree.NoParent);
        Grow(ref _takesInput, size, 0u);
        Grow(ref _ignoresLayout, size, false);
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
