using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// Pans every <see cref="PanZoom"/>: a middle or right press over its node starts a drag that moves the view with
/// the pointer until the button is let go, wherever the pointer goes meanwhile. The wheel's zoom is
/// <see cref="ScrollSystem"/>'s, as every wheel is.
/// </summary>
public sealed class PanZoomSystem(IPointerInputSource pointer) : QuerySystem<PanZoom, PointerIn>
{
    private bool _wasHeld;

    /// <summary>The view being dragged, where the drag started and its pan then.</summary>
    private Entity _held;
    private Vector2 _from, _panFrom;

    protected override void OnUpdate()
    {
        PointerInput input = pointer.Read();
        bool held = input.Middle || input.SecondaryPressed;
        bool pressed = held && !_wasHeld;
        _wasHeld = held;

        if (!held)
            _held = default;
        else if (pressed)
        {
            _held = Query.EachEntity(new Under(Query.Store, input.Position)).Found;
            if (!_held.IsNull)
                (_from, _panFrom) = (input.Position, _held.GetComponent<PanZoom>().Pan);
        }
        else if (!_held.IsNull && _held.HasComponent<PanZoom>())
            _held.GetComponent<PanZoom>().Pan = _panFrom + input.Position - _from;
    }

    /// <summary>A view the pointer is over (views aren't stacked, so any one).</summary>
    private struct Under(EntityStore store, Vector2 pointer) : IEachEntity<PanZoom, PointerIn>
    {
        public Entity Found;

        public void Execute(ref PanZoom view, ref PointerIn pointing, int id)
        {
            Entity entity = store.GetEntityById(id);
            if (pointing.Over(pointer) && !UiInputHit.IsOccluded(store, entity))
                Found = entity;
        }
    }
}
