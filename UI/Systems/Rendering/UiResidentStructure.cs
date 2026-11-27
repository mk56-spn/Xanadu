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

    public static ResidentNode LayerNode(Entity layer) => new()
    {
        Parent = ResidentTree.NoParent,
        Local = Transform2D.Identity,
        Opacity = layer.TryGetComponent(out Opacity fade) ? fade.Value : 1f,
    };

    public static ResidentNode EntityNode(Entity entity, int parent)
    {
        bool clips = entity.TryGetComponent(out UiContainer container) && container.Clip;
        bool input = TakesInput(entity);
        return new ResidentNode
        {
            TakesInput = input,
            Box = input ? entity.GetComponent<Rectangle>().Bounds : default,
            Parent = parent,
            Local = UiTransform.Local(entity, entity.GetComponent<Position>().Value),
            Opacity = Math.Clamp(UiTween.Pose(entity).Opacity, 0f, 1f),
            Clips = clips,
            Clip = clips ? entity.GetComponent<Rectangle>().Bounds : default,
        };
    }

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
