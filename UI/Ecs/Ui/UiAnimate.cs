using Friflo.Engine.ECS;
using Xanadu.Core.Timeline;
using Xanadu.Core.Tweens;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// One property of an entity on its way from one value to another. An entity holds one per property it is easing;
/// <c>UiAnimationSystem</c> writes the value each frame and takes it off once it lands.
/// </summary>
public struct UiEase(UiProperty property, Vector4 from, Vector4 to, Clip clip) : IRelation<UiProperty>
{
    public UiProperty Property = property;
    public Vector4 From = from;
    public Vector4 To = to;
    public Clip Clip = clip;

    public readonly UiProperty GetRelationKey() => Property;

    public readonly Vector4 Now => Vector4.Lerp(From, To, Clip.Progress);
}

/// <summary>
/// Eases real values: the property ends up holding what was asked for, and drawing follows it on the way. Never
/// something that moves the layout (<see cref="UiProperty.ReadByLayout"/>). For movement and fades over the top of a node, which leave its values alone, use <see cref="UiTween"/>.
/// </summary>
public static class UiAnimate
{
    /// <summary>
    /// Takes <paramref name="property"/> from what it is now to <paramref name="value"/>. Asked again for the same
    /// value it carries on; for another it turns from wherever it has got to. Safe to call every frame.
    /// Relations are structural in Friflo, so not from inside a query: collect, then call.
    /// </summary>
    public static void To<T>(Entity entity, UiProperty<T> property, T value, float seconds, EasePreset ease = EasePreset.CubicOut)
        where T : unmanaged
    {
        property.RequireAnimatable(entity);
        Vector4 to = UiProperty<T>.Pack(value);
        if (!property.TryRead(entity, out Vector4 now))
            return;

        bool easing = entity.TryGetRelation((UiProperty)property, out UiEase playing);
        if (easing ? playing.To == to : now == to)
            return;

        var next = new UiEase(property, now, to, Clip.FromNow(seconds).Eased(ease));
        entity.AddRelation(next);
    }

    /// <summary>Where the property is heading: the value it is easing to, or null when it is at rest.</summary>
    public static Vector4? Heading(Entity entity, UiProperty property) =>
        entity.TryGetRelation(property, out UiEase playing) ? playing.To : null;

    /// <summary>Stops easing the property, leaving it where it has got to.</summary>
    public static void Stop(Entity entity, UiProperty property) => entity.RemoveRelation<UiEase, UiProperty>(property);
}
