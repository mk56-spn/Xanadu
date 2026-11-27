using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Rendering;

/// <summary>
/// The resident tree's values on a quiet frame: positions, poses, fades, clips and input boxes, written through
/// <c>ref</c> by layout and tweens (which raises no event), compared with what <see cref="UiResidentSlots"/> last sent;
/// only the differences go to the host.
/// </summary>
internal sealed class UiResidentScan(EntityStore store, UiResidentSlots slots)
{
    // Layers are placed by the walk, never by their position.
    private readonly ArchetypeQuery<Rectangle, Drawable, VisualItem, Position> _plain = store.Query<Rectangle, Drawable, VisualItem, Position>()
        .WithoutAnyComponents(ComponentTypes.Get<UiRotation, UiPose, UiTweens, Layer>());
    private readonly ArchetypeQuery<Rectangle, Drawable, VisualItem, Position> _posed = store.Query<Rectangle, Drawable, VisualItem, Position>()
        .AnyComponents(ComponentTypes.Get<UiRotation, UiPose, UiTweens>())
        .WithoutAnyComponents(ComponentTypes.Get<Layer>());
    private readonly ArchetypeQuery<UiContainer, Rectangle, VisualItem> _containers = store.Query<UiContainer, Rectangle, VisualItem>();
    private readonly ArchetypeQuery<Layer, VisualItem> _layers = store.Query<Layer, VisualItem>();
    private readonly ArchetypeQuery<UiMaterial, VisualItem> _materials = store.Query<UiMaterial, VisualItem>();
    private readonly ArchetypeQuery<Rectangle, VisualItem> _inputs = store.Query<Rectangle, VisualItem>().AllTags(Tags.Get<TakesInput>());

    /// <summary>The per-frame values, compared with what was sent; only differences go to the host.</summary>
    public void Scan(IResidentTree tree)
    {
        ScanPositions(tree);
        _posed.EachEntity(new ScanPosed(store, slots, tree));
        _containers.EachEntity(new ScanClips(slots, tree));
        _layers.EachEntity(new ScanLayers(store, slots, tree));
        _materials.Each(new ScanMaterials());
        _inputs.EachEntity(new ScanInputs(slots, tree));
    }

    /// <summary>
    /// Entities placed by their position alone: a moved one sends its new place.
    /// The hot loop of a quiet frame, so it walks the position chunks against
    /// the flat array of last-sent origins and touches a slot only on a change.
    /// </summary>
    private void ScanPositions(IResidentTree tree)
    {
        foreach (var (_, _, _, positions, entities) in _plain.Chunks)
        {
            Span<Position> at = positions.Span;
            ReadOnlySpan<int> ids = entities.Ids;
            for (int i = 0; i < at.Length; i++)
            {
                int id = ids[i];
                Vector2 now = at[i].Value;
                if (id >= slots.OriginOf.Length || slots.OriginOf[id] == now)
                    continue;

                int slot = slots.SlotOf[id];
                if (slot < 0)
                    continue;

                ResidentNode node = slots.Sent[slot];
                node.Local = new Transform2D(0, now);
                slots.Sent[slot] = node;
                slots.OriginOf[id] = now;
                tree.Set(slot, node);
            }
        }
    }

    /// <summary>Turned, posed or tweened entities: their whole local place and fade, worked out again.</summary>
    private readonly record struct ScanPosed(EntityStore Store, UiResidentSlots Slots, IResidentTree Tree)
        : IEachEntity<Rectangle, Drawable, VisualItem, Position>
    {
        public void Execute(ref Rectangle rect, ref Drawable drawable, ref VisualItem visual, ref Position position, int id)
        {
            int slot = Slots.Of(id);
            if (slot < 0)
                return;

            Entity entity = Store.GetEntityById(id);
            ResidentNode node = Slots.Sent[slot];
            node.Local = UiTransform.Local(entity, position.Value);
            node.Opacity = Math.Clamp(UiTween.Pose(entity).Opacity, 0f, 1f);
            Slots.Send(Tree, slot, node);
        }
    }

    private readonly record struct ScanClips(UiResidentSlots Slots, IResidentTree Tree) : IEachEntity<UiContainer, Rectangle, VisualItem>
    {
        public void Execute(ref UiContainer container, ref Rectangle rect, ref VisualItem visual, int id)
        {
            int slot = Slots.Of(id);
            if (slot < 0)
                return;

            ResidentNode node = Slots.Sent[slot];
            node.Clips = container.Clip;
            node.Clip = container.Clip ? rect.Bounds : default;
            Slots.Send(Tree, slot, node);
        }
    }

    /// <summary>What the pointer hits: an input entity's box, resized by layout through <c>ref</c>, which raises no event.</summary>
    private readonly record struct ScanInputs(UiResidentSlots Slots, IResidentTree Tree) : IEachEntity<Rectangle, VisualItem>
    {
        public void Execute(ref Rectangle rect, ref VisualItem visual, int id)
        {
            int slot = Slots.Of(id);
            if (slot < 0 || !Slots.Sent[slot].TakesInput || Slots.Sent[slot].Box == rect.Bounds)
                return;

            ResidentNode node = Slots.Sent[slot];
            node.Box = rect.Bounds;
            Slots.Send(Tree, slot, node);
        }
    }

    private readonly record struct ScanLayers(EntityStore Store, UiResidentSlots Slots, IResidentTree Tree) : IEachEntity<Layer, VisualItem>
    {
        public void Execute(ref Layer layer, ref VisualItem visual, int id)
        {
            int slot = Slots.Of(id);
            if (slot < 0)
                return;

            ResidentNode node = UiResidentStructure.LayerNode(Store.GetEntityById(id));
            node.Paint = Slots.Sent[slot].Paint;
            Slots.Send(Tree, slot, node);
        }
    }

    private readonly struct ScanMaterials : IEach<UiMaterial, VisualItem>
    {
        public void Execute(ref UiMaterial material, ref VisualItem visual) =>
            CanvasServer.Current.SetMaterial(visual.Value, material.Material);
    }
}
