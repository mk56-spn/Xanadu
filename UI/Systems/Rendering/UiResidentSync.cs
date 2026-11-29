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
/// the one full walk, done the next frame. <b>Values</b> are mirrored components
/// (<see cref="UiMirror"/>), a GPU column each, which the canvas stack's systems
/// compose (Docs/render-graph.md "UI layout and hits on the GPU"): written through
/// <c>ref</c> by layout and tweens, which raises no event, so every frame each
/// column scans its chunks against what it last sent.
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
    private long _laidFrame = -1;

    /// <summary>Containers changed since the GPU last laid them out (<see cref="LayoutDirty"/>), and the frame the change went up.</summary>
    private readonly Dictionary<int, long> _laying = [];
    private readonly ArchetypeQuery<UiContainer> _changedLayout;
    private readonly List<int> _settled = [];

    private int _stamp;
    private readonly UiResidentSlots _slots = new();
    private readonly UiMirror _mirror;
    private readonly ArchetypeQuery<UiMaterial, VisualItem> _materials;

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
        _mirror = new UiMirror(store, _slots);
        _slots.Mirror = _mirror;
        _materials = store.Query<UiMaterial, VisualItem>();
        _changedLayout = store.Query<UiContainer>().AllTags(Tags.Get<LayoutDirty>()).WithDisabled();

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
            _slots.Bind(tree);
            _mirror.Bind(tree);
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

        timing.Begin(MountStep.Scan);
        _mirror.Scan();
        _materials.Each(new SendMaterials());
        // After the scan: this frame's recordings were drawn against the boxes it just sent.
        TakeLaid(tree);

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
        tree.Presses = _pointer.TryGetComponent(out PointerPresses presses) ? presses.Count : 0;
        ResidentHit hit = tree.Hit;
        if (!hit.Known)
            return;

        Entity target = hit.Any && hit.Slot < _slots.EntityOf.Length && _slots.Seen[hit.Slot] != 0 ? _slots.EntityOf[hit.Slot] : default;
        UiPointerEntity.Aim(_pointer, target, hit.Tested);
    }

    /// <summary>
    /// The GPU's layout, as last read back, onto each drawn entity's <see cref="Laid"/> and <see cref="PointerIn"/>; one
    /// whose box changed size is drawn again against it next frame (till then the GPU stretches the old drawing to the
    /// box it has).
    /// </summary>
    private void TakeLaid(IResidentTree tree)
    {
        _changedLayout.EachEntity(new Laying(_laying, tree.Frame));
        if (tree.LaidFrame == _laidFrame)
            return;

        _laidFrame = tree.LaidFrame;
        Settle();
        for (int slot = 0; slot < _slots.EntityOf.Length; slot++)
        {
            if (_slots.Seen[slot] == 0 || !tree.TryLaid(slot, out Vector4 b, out Vector2 at))
                continue;

            Entity entity = _slots.EntityOf[slot];
            if (entity.IsNull || !entity.HasComponent<Laid>())
                continue;

            ref Laid laid = ref entity.GetComponent<Laid>();
            var box = new Rect2(new Vector2(b.X, b.Y), new Vector2(b.Z - b.X, b.W - b.Y));
            bool resized = laid.Box.Size != box.Size;
            laid.Box = box;
            laid.Position = at;
            if (entity.HasComponent<PointerIn>() && tree.TryPointed(slot, out ResidentPointer pointer, out Vector2 tested))
                entity.GetComponent<PointerIn>() = Pointed(pointer, tested);
            if (resized)
                entity.AddTag<Dirty>();
        }
    }

    /// <summary>The GPU's answer about where the pointer is in a row, as its entity's <see cref="PointerIn"/>.</summary>
    private static PointerIn Pointed(in ResidentPointer p, Vector2 tested) => new()
    {
        Fraction = new Vector2(p.AtAndPerX.X, p.AtAndPerX.Y),
        PerX = new Vector2(p.AtAndPerX.Z, p.AtAndPerX.W),
        PerY = new Vector2(p.PerYAndCut.X, p.PerYAndCut.Y),
        Tested = tested,
        Left = new Rect2(new Vector2(p.Left.X, p.Left.Y), new Vector2(p.Left.Z - p.Left.X, p.Left.W - p.Left.Y)),
        Cut = p.PerYAndCut.Z == 1,
        Shows = p.PerYAndCut.Z != 2 && p.PerYAndCut.W == 0,
    };

    /// <summary>A container whose change went up by the frame now laid out is settled: its boxes are current.</summary>
    private void Settle()
    {
        _settled.Clear();
        foreach ((int id, long frame) in _laying)
            if (frame <= _laidFrame)
                _settled.Add(id);
        foreach (int id in _settled)
        {
            _laying.Remove(id);
            Entity entity = _store.GetEntityById(id);
            if (!entity.IsNull)
                entity.RemoveTag<LayoutDirty>();
        }
    }

    private void Repaint(IResidentTree tree)
    {
        foreach (int id in _repaint)
        {
            int slot = _slots.Of(id);
            if (slot < 0)
                continue;

            Entity entity = _slots.EntityOf[slot];
            ResidentPaint was = _slots.Paint[slot];
            _slots.SendPaint(tree, slot, UiNodePaint.Next(entity, was, was.Theme));
            if (!entity.IsNull && !entity.HasComponent<Layer>())
                _slots.SendTakesInput(slot, UiResidentStructure.TakesInput(entity));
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
            int slot = Place(tree, layer, z, theme);
            UiResidentStructure.SendLayer(tree, _slots, slot);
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
        int slot = Place(tree, entity, z, theme);
        UiResidentStructure.SendEntity(tree, _slots, slot, entity, parent);
        foreach (Entity child in entity.ChildEntities)
            Walk(tree, child, slot, z, layer, layerZ, theme);
    }

    /// <summary>The entity's row (made, or remade when its item changed), its paint sent if it moved, and its place in the order.</summary>
    private int Place(IResidentTree tree, Entity entity, int z, uint theme)
    {
        Handle item = entity.GetComponent<VisualItem>().Value;
        int slot = _slots.Of(entity.Id);
        if (slot >= 0 && _slots.ItemOf[slot] != item)
        {
            _slots.Drop(tree, slot);
            slot = -1;
        }

        bool made = slot < 0;
        if (made)
            slot = _slots.Take(tree, entity, item);
        _slots.SendPaint(tree, slot, UiNodePaint.Next(entity, made ? ResidentPaint.Rest(theme) : _slots.Paint[slot], theme));
        _slots.Seen[slot] = _stamp;
        _order.Add(slot);
        _z.Add(z);
        return slot;
    }

    /// <summary>Each container newly marked changed, stamped with the frame its change goes up in.</summary>
    private readonly record struct Laying(Dictionary<int, long> Into, long Frame) : IEachEntity<UiContainer>
    {
        public void Execute(ref UiContainer container, int id) => Into.TryAdd(id, Frame);
    }

    private readonly struct SendMaterials : IEach<UiMaterial, VisualItem>
    {
        public void Execute(ref UiMaterial material, ref VisualItem visual) =>
            CanvasServer.Current.SetMaterial(visual.Value, material.Material);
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
