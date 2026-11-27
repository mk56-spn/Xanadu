using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Rendering;

/// <summary>
/// What of an entity <see cref="UiResidentSync"/> sends: whether it is drawn, the node it gets, and which changes to it
/// are structure (a restructure next frame) rather than values (sent by the scan) or paint state (<see cref="UiNodePaint"/>).
/// </summary>
internal static class UiResidentStructure
{
    /// <summary>Components whose arrival or leaving is structure.</summary>
    public static readonly HashSet<Type> Components =
    [
        typeof(Layer), typeof(VisualItem), typeof(Drawable), typeof(Rectangle), typeof(Position), typeof(Text),
        typeof(DropdownOption), typeof(UiContainer), typeof(UiRotation), typeof(UiPose), typeof(UiTweens), typeof(Opacity),
    ];

    /// <summary>Components whose value (not just presence) is structure: the z of layers and loose entities.</summary>
    public static readonly HashSet<Type> Values = [typeof(Layer), typeof(Drawable)];

    /// <summary>Tags that hide a subtree or move an entity's z.</summary>
    public static readonly Tags Tags = MakeTags();

    /// <summary>A layer's components: under the mount, unplaced, its fade.</summary>
    public static void SendLayer(IResidentTree tree, UiResidentSlots slots, int slot, Entity layer)
    {
        slots.SendParent(tree, slot, ResidentTree.NoParent);
        slots.SendPlace(tree, slot, Transform2D.Identity);
        slots.SendFade(tree, slot, layer.TryGetComponent(out Opacity fade) ? fade.Value : 1f);
        slots.SendCut(tree, slot, null);
        slots.SendHitBox(tree, slot, null);
    }

    /// <summary>A drawn entity's components: its parent row, place, fade, the cut it gives its children, its hit box.</summary>
    public static void SendEntity(IResidentTree tree, UiResidentSlots slots, int slot, Entity entity, int parent)
    {
        slots.SendParent(tree, slot, parent);
        slots.SendPlace(tree, slot, UiTransform.Local(entity, entity.GetComponent<Position>().Value));
        slots.SendFade(tree, slot, Math.Clamp(UiTween.Pose(entity).Opacity, 0f, 1f));
        slots.SendCut(tree, slot, Cut(entity));
        slots.SendHitBox(tree, slot, HitBox(entity));
    }

    /// <summary>The cut a clipping container gives its children: its box, in its own space.</summary>
    public static Rect2? Cut(Entity entity) =>
        entity.TryGetComponent(out UiContainer container) && container.Clip ? entity.GetComponent<Rectangle>().Bounds : null;

    /// <summary>Where the pointer lands on it: its box, when it takes input and isn't greyed out.</summary>
    public static Rect2? HitBox(Entity entity) =>
        TakesInput(entity) && entity.TryGetComponent(out Rectangle rect) ? rect.Bounds : null;

    /// <summary>Whether the pointer can land on it: it takes input and isn't greyed out.</summary>
    public static bool TakesInput(Entity entity) => entity.Tags.Has<TakesInput>() && !entity.Tags.Has<UiDisabled>();

    private static Tags MakeTags()
    {
        var tags = new Tags();
        tags.Add<Disabled>();
        tags.Add<CanvasHidden>();
        tags.Add<UiBackground>();
        tags.Add<DropdownListPanel>();
        tags.Add<UiOverlayItem>();
        tags.Add<UiOverlay>();
        tags.Add<UiSliderFill>();
        tags.Add<UiRaised>();
        tags.Add<TakesInput>();
        tags.Add<ButtonVisual>();
        return tags;
    }

    public static bool IsDrawn(Entity entity) =>
        entity.HasComponent<VisualItem>() && entity.HasComponent<Drawable>() &&
        entity.HasComponent<Rectangle>() && entity.HasComponent<Position>();
}
