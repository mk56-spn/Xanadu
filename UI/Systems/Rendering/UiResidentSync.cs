using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Rendering;

/// <summary>
/// Keeps the UI's drawn entities in a host <see cref="IResidentTree"/>
/// (Docs/host.md §5.3), so the host places and orders them on the GPU and
/// a quiet frame walks no tree.
/// </summary>
/// <remarks>
/// Two speeds. <b>Structure</b> (which entities draw, their parents, z and
/// order) changes only through Friflo's own events: tags, components added or
/// removed, children, entities made or deleted; any of them marks a restructure,
/// the one full walk, done the next frame. <b>Values</b> (positions, poses, tween
/// fades, layer fades, container clips) are written through <c>ref</c> by
/// layout and tweens, which raises no event, so every frame a flat scan over
/// the component chunks compares them with what was last sent and sends only
/// the differences.
/// </remarks>
internal sealed class UiResidentSync
{

    private readonly EntityStore _store;
    private readonly ArchetypeQuery<Layer, VisualItem> _layers;
    private readonly ArchetypeQuery<Rectangle, Drawable, VisualItem, Position> _drawn;
    private readonly ArchetypeQuery<Rectangle, Drawable, VisualItem, Position> _drawnAll;
    private Entity _pointer;

    private IResidentTree? _tree;
    private bool _restructure = true;
    private int _lastDrawnCount = -1, _lastLayerCount = -1;

    private int _stamp;
    private readonly UiResidentSlots _slots = new();
    private readonly UiResidentScan _scan;

    private readonly List<Entity> _layerOrder = [];
    private readonly Dictionary<int, List<Entity>> _loose = [];
    private readonly List<int> _order = [];
    private readonly List<int> _z = [];

    /// <summary>Entities whose state tags moved since the last sync: their paint goes again.</summary>
    private readonly List<int> _repaint = [];

    public UiResidentSync(EntityStore store)
    {
        _store = store;
        _layers = store.Query<Layer, VisualItem>();
        _drawn = store.Query<Rectangle, Drawable, VisualItem, Position>();
        _drawnAll = store.Query<Rectangle, Drawable, VisualItem, Position>().WithDisabled();
        _scan = new UiResidentScan(store, _slots);

        store.OnTagsChanged += changed =>
        {
            if (changed.ChangedTags.HasAny(UiResidentStructure.Tags))
                _restructure = true;
            if (changed.ChangedTags.HasAny(UiNodePaint.StateTags))
                _repaint.Add(changed.EntityId);
        };
        store.OnComponentAdded += Component;
        store.OnComponentRemoved += Component;
        store.OnChildEntitiesChanged += _ => _restructure = true;
        store.OnEntityCreate += _ => _restructure = true;
        store.OnEntityDelete += _ => _restructure = true;
    }

    private void Component(ComponentChanged changed)
    {
        Type type = changed.ComponentType.Type;
        if (changed.Action == ComponentChangedAction.Update ? UiResidentStructure.Values.Contains(type) : UiResidentStructure.Components.Contains(type))
            _restructure = true;
    }

    /// <summary>Brings <paramref name="tree"/> up to date for this frame.</summary>
    public void Sync(IResidentTree tree, ICanvasCollector timing)
    {
        if (_tree != tree)
        {
            _tree = tree;
            _restructure = true;
        }

        // A safety net for changes that slip past the events (batches, command buffers).
        int drawn = _drawnAll.Count, layers = _layers.Count;
        if (drawn != _lastDrawnCount || layers != _lastLayerCount)
        {
            _lastDrawnCount = drawn;
            _lastLayerCount = layers;
            _restructure = true;
        }

        if (_restructure)
        {
            timing.Begin(MountStep.Restructure);
            _restructure = false;
            Restructure(tree);
        }
        else
        {
            timing.Begin(MountStep.Scan);
            _scan.Scan(tree);
        }

        Repaint(tree);
        Point(tree);
    }

    /// <summary>Hands the tree the pointer, and points the pointer at what the GPU last found under it.</summary>
    private void Point(IResidentTree tree)
    {
        if (_pointer.IsNull)
            _pointer = UiPointerEntity.Find(_store);
        if (_pointer.IsNull)
            return;

        tree.Pointer = _pointer.GetComponent<Position>().Value;
        ResidentHit hit = tree.Hit;
        if (!hit.Known)
            return;

        Entity target = hit.Any && hit.Slot < _slots.EntityOf.Length && _slots.Seen[hit.Slot] != 0 &&
                        _slots.Generation[hit.Slot] == hit.Generation
            ? _slots.EntityOf[hit.Slot]
            : default;
        UiPointerEntity.Aim(_pointer, target, hit.Tested);
    }

    private void Repaint(IResidentTree tree)
    {
        foreach (int id in _repaint)
        {
            int slot = _slots.Of(id);
            if (slot < 0)
                continue;

            Entity entity = _slots.EntityOf[slot];
            ResidentNode node = _slots.Sent[slot];
            node.Paint = UiNodePaint.Next(entity, node.Paint, node.Paint.Theme);
            if (!entity.IsNull && entity.HasComponent<Rectangle>())
            {
                node.TakesInput = UiResidentStructure.TakesInput(entity);
                node.Box = node.TakesInput ? entity.GetComponent<Rectangle>().Bounds : default;
            }

            _slots.Send(tree, slot, node);
        }

        _repaint.Clear();
    }

    // ---- Structure ----------------------------------------------------------

    private void Restructure(IResidentTree tree)
    {
        _stamp++;
        _order.Clear();
        _z.Clear();
        _layerOrder.Clear();
        _layers.EachEntity(new CollectLayers(_store, _layerOrder));
        _layerOrder.Sort(static (a, b) =>
        {
            int z = a.GetComponent<Layer>().ZIndex.CompareTo(b.GetComponent<Layer>().ZIndex);
            return z != 0 ? z : a.Id.CompareTo(b.Id);
        });

        foreach (List<Entity> list in _loose.Values)
            list.Clear();
        _drawn.EachEntity(new CollectLoose(_store, _loose));

        var placed = new HashSet<int>();
        foreach (Entity layer in _layerOrder)
        {
            if (layer.Tags.Has<CanvasHidden>())
                continue;

            int z = layer.GetComponent<Layer>().ZIndex;
            uint theme = UiNodePaint.ThemeOf(layer, 0);
            int slot = Place(tree, layer, UiResidentStructure.LayerNode(layer), z, theme);
            foreach (Entity child in layer.ChildEntities)
                Walk(tree, child, slot, z, slot, z, theme);

            // Loose entities hang under the first layer of their z.
            if (placed.Add(z) && _loose.TryGetValue(z, out List<Entity>? loose))
            {
                foreach (Entity entity in loose)
                    Walk(tree, entity, slot, z, slot, z, theme);
            }
        }

        for (int slot = 0; slot < _slots.Seen.Length; slot++)
        {
            if (_slots.Seen[slot] == 0 || _slots.Seen[slot] == _stamp)
                continue;

            _slots.Drop(tree, slot);
        }

        tree.SetOrder(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_order),
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_z));
    }

    private void Walk(IResidentTree tree, Entity entity, int parent, int parentZ, int layer, int layerZ, uint theme)
    {
        theme = UiNodePaint.ThemeOf(entity, theme);
        if (!entity.Enabled || entity.Tags.Has<CanvasHidden>() || entity.HasComponent<Layer>())
            return;

        if (!UiResidentStructure.IsDrawn(entity))
        {
            // Its children hang under the layer, as they would without it.
            foreach (Entity child in entity.ChildEntities)
                Walk(tree, child, layer, layerZ, layer, layerZ, theme);
            return;
        }

        int z = parentZ + UiCanvasMount.LocalZIndex(entity);
        int slot = Place(tree, entity, UiResidentStructure.EntityNode(entity, parent), z, theme);
        foreach (Entity child in entity.ChildEntities)
            Walk(tree, child, slot, z, layer, layerZ, theme);
    }

    /// <summary>The entity's slot (made, or remade when its item changed), its node sent if it changed, and its place in the order.</summary>
    private int Place(IResidentTree tree, Entity entity, ResidentNode node, int z, uint theme)
    {
        Handle item = entity.GetComponent<VisualItem>().Value;
        int slot = _slots.Of(entity.Id);
        if (slot >= 0 && _slots.ItemOf[slot] != item)
        {
            _slots.Drop(tree, slot);
            slot = -1;
        }

        node.Paint = UiNodePaint.Next(entity, slot >= 0 ? _slots.Sent[slot].Paint : ResidentPaint.Rest(theme), theme);
        if (slot < 0)
            slot = _slots.Take(tree, entity, item, node);
        else
        {
            node.Generation = _slots.Generation[slot];
            _slots.Send(tree, slot, node);
        }

        _slots.Seen[slot] = _stamp;
        _order.Add(slot);
        _z.Add(z);
        return slot;
    }

    private readonly record struct CollectLayers(EntityStore Store, List<Entity> Into) : IEachEntity<Layer, VisualItem>
    {
        public void Execute(ref Layer layer, ref VisualItem visual, int id) => Into.Add(Store.GetEntityById(id));
    }

    /// <summary>Drawn entities with no drawn parent and no layer above them: they hang under the layer their z names.</summary>
    private readonly record struct CollectLoose(EntityStore Store, Dictionary<int, List<Entity>> Into)
        : IEachEntity<Rectangle, Drawable, VisualItem, Position>
    {
        public void Execute(ref Rectangle rect, ref Drawable drawable, ref VisualItem visual, ref Position position, int id)
        {
            Entity entity = Store.GetEntityById(id);
            for (Entity node = entity.Parent; !node.IsNull; node = node.Parent)
            {
                if (node.HasComponent<Layer>() || node.HasComponent<VisualItem>())
                    return;
            }

            if (!Into.TryGetValue(drawable.ZIndex, out List<Entity>? list))
                Into[drawable.ZIndex] = list = [];
            list.Add(entity);
        }
    }
}
