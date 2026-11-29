using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core.Tweens;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Ui.Systems.Layout;

/// <summary>
/// Writes every easing property's value for this frame (<see cref="UiEase"/>), dropping the ones that have landed,
/// then hides the nodes whose time is up (<see cref="HideAt"/>). Tween layers need no step: they are sampled when drawn.
/// </summary>
public sealed class UiAnimationSystem : QuerySystem<HideAt>
{
    private readonly List<(Entity Entity, UiProperty Property)> _landed = [];

    protected override void OnUpdate()
    {
        Step(Query.Store);
        Query.EachEntity(new Hide(Query.Store, CommandBuffer, ClipClocks.Seconds));
    }

    private void Step(EntityStore store)
    {
        var (entities, eases) = store.EntityRelations<UiEase>().Pairs;
        for (int i = 0; i < entities.Count; i++)
        {
            Entity entity = entities[i];
            ref UiEase ease = ref eases[i];
            bool landed = ease.Clip.Finished;
            ease.Property.Write(entity, landed ? ease.To : ease.Now, CommandBuffer);
            if (landed)
                _landed.Add((entity, ease.Property));
        }

        // Removing a relation moves the others about, so only once they have all been read.
        foreach ((Entity entity, UiProperty property) in _landed)
            UiAnimate.Stop(entity, property);
        _landed.Clear();
    }

    private readonly record struct Hide(EntityStore Store, CommandBuffer Buffer, float Now) : IEachEntity<HideAt>
    {
        public void Execute(ref HideAt hide, int id)
        {
            if (Now < hide.At)
                return;

            Entity entity = Store.GetEntityById(id);
            UiMotions.Forget(entity);
            Buffer.RemoveComponent<HideAt>(id);
            UiLayout.SetHidden(entity, Buffer, true);
        }
    }
}
