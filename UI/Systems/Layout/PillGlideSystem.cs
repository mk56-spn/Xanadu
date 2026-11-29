using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Layout;

/// <summary>
/// After layout: each <see cref="FollowsPicked"/> node takes its <see cref="Picked"/> sibling's place and size,
/// easing there over <see cref="UiNode.PillSeconds"/> when the pick moves (<see cref="UiAnimate"/>). It has no size
/// until a sibling is picked, and takes the first one's at once rather than gliding to it from nothing.
/// </summary>
public sealed class PillGlideSystem : QuerySystem<Rectangle, Position>
{
    private readonly List<(Entity Pill, Vector2 At, Vector2 Size)> _follows = [];

    public PillGlideSystem() => Filter.AllTags(Tags.Get<FollowsPicked>());

    protected override void OnUpdate()
    {
        Query.EachEntity(new Follow(Query.Store, _follows));

        // Easing adds a relation, which the query can't be open for.
        foreach ((Entity pill, Vector2 at, Vector2 size) in _follows)
        {
            if (pill.GetComponent<Rectangle>().Bounds.Size == Vector2.Zero)
            {
                UiProperties.Place.Write(pill, UiProperty<Vector2>.Pack(at), CommandBuffer);
                UiProperties.Size.Write(pill, UiProperty<Vector2>.Pack(size), CommandBuffer);
            }
            else
            {
                UiAnimate.To(pill, UiProperties.Place, at, UiNode.PillSeconds);
                UiAnimate.To(pill, UiProperties.Size, size, UiNode.PillSeconds);
            }
        }

        _follows.Clear();
    }

    private readonly record struct Follow(EntityStore Store, List<(Entity, Vector2, Vector2)> Found)
        : IEachEntity<Rectangle, Position>
    {
        public void Execute(ref Rectangle rect, ref Position position, int id)
        {
            Entity pill = Store.GetEntityById(id);
            Entity picked = PickedSibling(pill);
            if (picked.IsNull || !picked.HasComponent<Laid>())
                return;

            Laid laid = picked.GetComponent<Laid>();
            if (laid.Box.Size != Vector2.Zero)
                Found.Add((pill, laid.Position, laid.Box.Size));
        }

        private static Entity PickedSibling(Entity pill)
        {
            foreach (Entity sibling in pill.Parent.ChildEntities)
            {
                if (sibling.Tags.Has<Picked>())
                    return sibling;
            }

            return default;
        }
    }
}
