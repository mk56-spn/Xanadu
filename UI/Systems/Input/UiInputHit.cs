using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Ui.Systems.Input;

/// <summary>
/// Hit-test occlusion queries backed by the store's <see cref="UiPointer"/> and its GPU-computed
/// <see cref="PointerTarget"/>. Any system reading the raw pointer or wheel asks here so surfaces that
/// take input (debug panels, modals, context menus, expanded previews) stop input within their rects.
/// </summary>
public static class UiInputHit
{
    /// <summary>The topmost active <see cref="TakesInput"/> entity under the pointer, or null.</summary>
    public static Entity Target(EntityStore store)
    {
        Entity pointer = UiPointerEntity.Find(store);
        if (pointer.IsNull || !pointer.TryGetComponent(out PointerTarget over))
            return default;

        Entity target = over.Target;
        return !target.IsNull && target.Enabled && target.Tags.Has<TakesInput>() && !target.Tags.Has<UiDisabled>()
            ? target
            : default;
    }

    /// <summary>
    /// Whether another <see cref="TakesInput"/> surface on the same or a higher layer covers
    /// <paramref name="entity"/> under the pointer (neither <paramref name="entity"/> itself, nor an ancestor
    /// holding it, nor a descendant inside it).
    /// </summary>
    public static bool IsOccluded(EntityStore store, Entity entity)
    {
        Entity target = Target(store);
        if (target.IsNull || entity.IsNull)
            return false;

        if (SameLineage(target, entity))
            return false;

        return LayerZ(target) >= LayerZ(entity);
    }

    /// <summary>The layer z-index of <paramref name="entity"/> (its ancestor <see cref="Layer"/>, else its <see cref="Drawable"/>).</summary>
    public static int LayerZ(Entity entity)
    {
        for (Entity at = entity; !at.IsNull; at = at.Parent)
        {
            if (at.TryGetComponent(out Layer layer))
                return layer.ZIndex;
        }

        return entity.TryGetComponent(out Drawable drawable) ? drawable.ZIndex : int.MinValue;
    }

    /// <summary>Whether <paramref name="a"/> and <paramref name="b"/> are the same entity or one is an ancestor of the other.</summary>
    public static bool SameLineage(Entity a, Entity b) =>
        a.Id == b.Id || IsAncestor(a, b) || IsAncestor(b, a);

    private static bool IsAncestor(Entity outer, Entity inner)
    {
        for (Entity at = inner.Parent; !at.IsNull; at = at.Parent)
        {
            if (at.Id == outer.Id)
                return true;
        }

        return false;
    }
}
