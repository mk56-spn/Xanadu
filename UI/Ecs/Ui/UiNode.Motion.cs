namespace Xanadu.Ui.Ecs.Ui;

using Xanadu.Core.Timeline;

public readonly partial struct UiNode
{
    /// <summary>Plays <paramref name="motion"/> every time the node is shown, starting now if it already is.</summary>
    public UiNode Enters(UiMotion motion)
    {
        if (!IsNull)
            UiMotions.EnterOnShow(_entity, motion);
        return this;
    }

    /// <summary>Shows the node, bringing it in.</summary>
    public UiNode Enter(UiMotion motion)
    {
        if (!IsNull)
            UiMotions.Enter(_entity, motion);
        return this;
    }

    /// <summary>Takes the node out, then hides it.</summary>
    public UiNode Leave(UiMotion motion)
    {
        if (!IsNull)
            UiMotions.Leave(_entity, motion);
        return this;
    }

    /// <summary>Eases one of the node's values (<see cref="UiAnimate.To{T}"/>).</summary>
    public UiNode Ease<T>(UiProperty<T> property, T value, float seconds = UiMotion.Normal, EasePreset ease = EasePreset.CubicOut)
        where T : unmanaged
    {
        if (!IsNull)
            UiAnimate.To(_entity, property, value, seconds, ease);
        return this;
    }
}
