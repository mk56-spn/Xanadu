using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Core.Timeline;
using Xanadu.Core.Tweens;
using Xanadu.Ui.Ecs.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Layout;

/// <summary>
/// After layout: each <see cref="FollowsPicked"/> node takes its <see cref="Picked"/> sibling's place and size,
/// gliding there over <see cref="UiNode.PillSeconds"/> when the pick moves (<see cref="Glide"/>). It has no size
/// until a sibling is picked.
/// </summary>
public sealed class PillGlideSystem : QuerySystem<Glide, Rectangle, Position>
{
    public PillGlideSystem() => Filter.AllTags(Tags.Get<FollowsPicked>());

    protected override void OnUpdate() => Query.EachEntity(new Follow(Query.Store, CommandBuffer));

    private readonly record struct Follow(EntityStore Store, CommandBuffer Buffer) : IEachEntity<Glide, Rectangle, Position>
    {
        public void Execute(ref Glide glide, ref Rectangle rect, ref Position position, int id)
        {
            Entity pill = Store.GetEntityById(id);
            Entity picked = PickedSibling(pill);
            if (picked.IsNull || !picked.HasComponent<Position>())
                return;

            Vector2 at = picked.GetComponent<Position>().Value;
            Vector2 size = picked.GetComponent<Rectangle>().Bounds.Size;
            if (size == Vector2.Zero)
                return;

            if (!glide.Placed)
            {
                glide = new Glide { FromAt = at, FromSize = size, ToAt = at, ToSize = size, Placed = true };
            }
            else if (glide.ToAt != at || glide.ToSize != size)
            {
                // From wherever it is now, so a pick mid-glide turns smoothly.
                (glide.FromAt, glide.FromSize) = (glide.Clip.Mixed(glide.FromAt, glide.ToAt), glide.Clip.Mixed(glide.FromSize, glide.ToSize));
                (glide.ToAt, glide.ToSize) = (at, size);
                glide.Clip = Clip.FromNow(UiNode.PillSeconds).Eased(EasePreset.CubicOut);
            }

            Vector2 shownAt = glide.Clip.Mixed(glide.FromAt, glide.ToAt);
            Vector2 shownSize = glide.Clip.Mixed(glide.FromSize, glide.ToSize);
            if (position.Value != shownAt)
            {
                position.Value = shownAt;
                Buffer.AddTag<Moved>(id);
            }

            if (rect.Bounds.Size != shownSize)
            {
                rect.Bounds = new Rect2(-shownSize / 2, shownSize);
                Buffer.AddTag<Dirty>(id);
            }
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
