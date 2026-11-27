using Friflo.Engine.ECS;
using Xanadu.Core;

namespace Xanadu.Ui.Ecs.Ui;

public readonly partial struct UiNode
{
    /// <summary>How long the pill takes to glide to a newly picked child.</summary>
    public const float PillSeconds = 0.22f;

    /// <summary>
    /// A row of choices (tabs, steps) with a pill in the chosen colour behind the picked one, which glides to the
    /// next one picked (<see cref="Pick"/>). Its children should be quiet (no fill of their own), so the pill shows.
    /// </summary>
    public UiNode PillStrip()
    {
        UiNode strip = Row();
        // No size until a child is picked, so it draws nothing till then.
        UiNode pill = strip.Rect(UiPaint.Role(UiPaint.Slot.ChosenFill)).With(new Glide());
        pill.Entity.AddTag<FollowsPicked>();
        pill.Entity.AddTag<LayoutIgnore>();
        return strip;
    }

    /// <summary>Makes this the picked child of its strip (<see cref="PillStrip"/>): the pill glides to it.</summary>
    public UiNode Pick()
    {
        if (IsNull)
            return this;
        foreach (Entity sibling in Entity.Parent.ChildEntities)
        {
            if (sibling != Entity && sibling.Tags.Has<Picked>())
                sibling.RemoveTag<Picked>();
        }

        if (!Entity.Tags.Has<Picked>())
            Entity.AddTag<Picked>();
        return this;
    }
}
