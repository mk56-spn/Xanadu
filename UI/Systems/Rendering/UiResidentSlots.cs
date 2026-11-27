using Friflo.Engine.ECS;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Rendering;

/// <summary>
/// The resident tree's slot table: which entity holds each slot, the item it was made for, the node last sent and
/// the restructure it was last seen in, and by entity id its slot and the origin last sent (flat arrays, so the
/// position scan of a quiet frame reads two of them).
/// </summary>
internal sealed class UiResidentSlots
{
    /// <summary>Each entity's slot, by entity id; -1 for none.</summary>
    public int[] SlotOf = [];

    /// <summary>The origin last sent for each entity, by entity id (NaN for none).</summary>
    public Vector2[] OriginOf = [];

    public Entity[] EntityOf = [];
    public Handle[] ItemOf = [];
    public ResidentNode[] Sent = [];
    public int[] Seen = [];

    /// <summary>By slot: counts up each time the slot is given to a new entity, so a hit read back late is checked.</summary>
    public uint[] Generation = [];

    public int Of(int id) => id < SlotOf.Length ? SlotOf[id] : -1;

    /// <summary>A new slot for <paramref name="entity"/>, its node sent whole.</summary>
    public int Take(IResidentTree tree, Entity entity, Handle item, ResidentNode node)
    {
        int slot = tree.Add(item);
        Grow(slot);
        node.Generation = ++Generation[slot];
        Grow(ref SlotOf, entity.Id + 1, -1);
        SlotOf[entity.Id] = slot;
        EntityOf[slot] = entity;
        ItemOf[slot] = item;
        Sent[slot] = node;
        tree.Set(slot, node);
        Grow(ref OriginOf, entity.Id + 1, new Vector2(float.NaN));
        OriginOf[entity.Id] = node.Local.Origin;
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

    /// <summary>Sends <paramref name="node"/> when it differs from what the slot last sent.</summary>
    public void Send(IResidentTree tree, int slot, in ResidentNode node)
    {
        if (Sent[slot].Same(node))
            return;

        Sent[slot] = node;
        tree.Set(slot, node);
        if (EntityOf[slot] is { IsNull: false } entity && entity.Id < OriginOf.Length)
            OriginOf[entity.Id] = node.Local.Origin;
    }

    private void Grow(int slot)
    {
        int size = slot + 1;
        Grow(ref EntityOf, size, default);
        Grow(ref ItemOf, size, default);
        Grow(ref Sent, size, default);
        Grow(ref Seen, size, 0);
        Grow(ref Generation, size, 0u);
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
