using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>Keeps every <see cref="PointerAt"/> on the live pointer, through its node's <see cref="PointerIn"/>.</summary>
public sealed class PointerAtSystem(IPointerInputSource pointer) : QuerySystem<PointerAt, PointerIn>
{
    protected override void OnUpdate() => Query.EachEntity(new Follow(Query.Store, pointer.Read()));

    private readonly struct Follow(EntityStore store, PointerInput input) : IEachEntity<PointerAt, PointerIn>
    {
        public void Execute(ref PointerAt at, ref PointerIn pointing, int id)
        {
            Entity entity = store.GetEntityById(id);
            at.Fraction = pointing.At(input.Position);
            at.Over = pointing.Over(input.Position) && !UiInputHit.IsOccluded(store, entity);
            at.Held = input.Pressed;
        }
    }
}
