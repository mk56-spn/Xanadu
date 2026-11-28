using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// Scrolls the ECS viewport or pooled list (<see cref="UiList"/>) under the
/// pointer. It takes the wheel only when there is one, leaving the notches for
/// the host's own wheel behaviour otherwise. A viewport's offset is held to its
/// content (layout hangs the content by it, on the GPU); lists are fitted to
/// their viewports each frame, so a resize shows more or fewer rows.
/// </summary>
public sealed partial class ScrollSystem(
    IPointerInputSource? pointerSource = null,
    IWheelSource? wheel = null) : QuerySystem<ScrollOffset, Laid>
{
    protected override void OnUpdate()
    {
        if (pointerSource is not null && wheel is { Notches: not 0 })
        {
            var topmost = new Topmost(Query.Store, pointerSource.Read().Position);
            topmost = Query.EachEntity(topmost);
            topmost = Lists.EachEntity(topmost);
            Entity target = topmost.Target;
            if (!target.IsNull && target.HasComponent<UiList>())
                Scroll(target, wheel.TakeWheel());
            else if (!target.IsNull)
                target.GetComponent<ScrollOffset>().Value -= wheel.TakeWheel() * 48f;
        }

        Query.EachEntity(new HoldOffsets(Query.Store));
        SettleLists();
    }

    /// <summary>The z index of the layer a viewport draws on, so the topmost one takes the wheel.</summary>
    private static int LayerZ(Entity entity)
    {
        for (; !entity.IsNull; entity = entity.Parent)
        {
            if (entity.TryGetComponent(out Layer layer))
                return layer.ZIndex;
        }
        return int.MinValue;
    }

    /// <summary>The viewport or list under the pointer on the topmost layer.</summary>
    private struct Topmost(EntityStore store, Vector2 pointer) : IEachEntity<ScrollOffset, Laid>, IEachEntity<UiList, Laid>
    {
        public Entity Target;

        public void Execute(ref ScrollOffset view, ref Laid laid, int id) => Consider(id);

        public void Execute(ref UiList list, ref Laid laid, int id) => Consider(id);

        private void Consider(int id)
        {
            Entity entity = store.GetEntityById(id);
            if (UiLayout.Box(entity).HasPoint(pointer) && (Target.IsNull || LayerZ(entity) > LayerZ(Target)))
                Target = entity;
        }
    }

    /// <summary>Holds each viewport's offset between its top and as far as its content (its first child) scrolls.</summary>
    private readonly record struct HoldOffsets(EntityStore Store) : IEachEntity<ScrollOffset, Laid>
    {
        public void Execute(ref ScrollOffset view, ref Laid laid, int id)
        {
            Entity viewport = Store.GetEntityById(id);
            Entity body = viewport.ChildCount > 0 ? viewport.ChildEntities[0] : default;
            if (body.IsNull || !body.HasComponent<Laid>())
                return;

            float room = laid.Box.Size.Y, height = body.GetComponent<Laid>().Box.Size.Y;
            view.Value = Math.Clamp(view.Value, 0, Math.Max(0, height - room));
        }
    }
}
