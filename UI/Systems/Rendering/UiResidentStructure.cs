using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Rendering;

/// <summary>
/// What of an entity <see cref="UiResidentSync"/> sends: whether it is drawn, the row it gets, and which changes to it
/// are structure (a restructure next frame) rather than values (mirrored components, <see cref="UiMirror"/>) or paint
/// state (<see cref="UiNodePaint"/>).
/// </summary>
internal static class UiResidentStructure
{
    /// <summary>Components whose arrival or leaving is structure; mirrored ones (<see cref="UiMirror"/>) aren't.</summary>
    public static readonly HashSet<Type> Components =
    [
        typeof(Layer), typeof(VisualItem), typeof(Drawable), typeof(Rectangle), typeof(Position), typeof(Text),
    ];

    /// <summary>Components whose value (not just presence) is structure: the z of layers and loose entities.</summary>
    public static readonly HashSet<Type> Values = [typeof(Layer), typeof(Drawable)];

    /// <summary>Tags that hide a subtree or move an entity's z.</summary>
    public static readonly Tags Tags = MakeTags();

    /// <summary>A layer's row: under the mount, taking no pointer; its fade is its <see cref="Opacity"/>, mirrored.</summary>
    public static void SendLayer(IResidentTree tree, UiResidentSlots slots, int slot)
    {
        slots.SendParent(tree, slot, ResidentTree.NoParent);
        slots.SendTakesInput(slot, 0);
    }

    /// <summary>A drawn entity's row: its parent row and whether the pointer lands on it; the rest is mirrored components.</summary>
    public static void SendEntity(IResidentTree tree, UiResidentSlots slots, int slot, Entity entity, int parent)
    {
        slots.SendParent(tree, slot, parent);
        slots.SendTakesInput(slot, TakesInput(entity));
        slots.SendIgnoresLayout(slot, entity.Tags.Has<LayoutIgnore>());
    }

    /// <summary>
    /// The <c>takesInput</c> column: 0 when the pointer can't land on it (it takes none, or is greyed out), 2 when it
    /// lights while it does (a button, or something with a tooltip), else 1.
    /// </summary>
    public static uint TakesInput(Entity entity) =>
        !entity.Tags.Has<TakesInput>() || entity.Tags.Has<UiDisabled>() ? 0u
        : entity.Tags.Has<ButtonVisual>() || entity.HasComponent<UiTooltip>() ? 2u : 1u;

    private static Tags MakeTags()
    {
        var tags = new Tags();
        tags.Add<Disabled>();
        tags.Add<CanvasHidden>();
        tags.Add<UiBackground>();
        tags.Add<DropdownListPanel>();
        tags.Add<DropdownItem>();
        tags.Add<UiOverlayItem>();
        tags.Add<UiOverlay>();
        tags.Add<UiSliderFill>();
        tags.Add<UiRaised>();
        tags.Add<TakesInput>();
        tags.Add<ButtonVisual>();
        tags.Add<LayoutIgnore>();
        return tags;
    }

    public static bool IsDrawn(Entity entity) =>
        entity.HasComponent<VisualItem>() && entity.HasComponent<Drawable>() &&
        entity.HasComponent<Rectangle>() && entity.HasComponent<Position>();
}
