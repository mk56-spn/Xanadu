namespace Xanadu.Ui.Ecs.Ui;

using Friflo.Engine.ECS;
using Xanadu.Core.Keys;
using Xanadu.Core.Timeline;

public readonly partial struct UiNode
{
    /// <summary>What a clip's channels call this node (<see cref="UiClips"/>).</summary>
    public UiNode Named(string name)
    {
        if (!IsNull)
            _entity.AddComponent(new EntityName(name));
        return this;
    }

    /// <summary>Plays a keyed clip on the node and the named nodes under it.</summary>
    public UiNode Play(KeyClip clip, float delay = 0f)
    {
        if (!IsNull)
            UiClips.Play(_entity, clip, delay);
        return this;
    }

    /// <summary>Plays <paramref name="motion"/> every time the node is shown, starting now if it already is.</summary>
    public UiNode Enters(UiMotion motion)
    {
        if (!IsNull)
            UiMotions.EnterOnShow(_entity, motion);
        return this;
    }

    /// <summary>No motion when shown, whatever its kind does by default (<see cref="UiDefaultMotions"/>).</summary>
    public UiNode Still()
    {
        if (!IsNull)
            UiMotions.Still(_entity);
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
