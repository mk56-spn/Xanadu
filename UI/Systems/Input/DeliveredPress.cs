using Friflo.Engine.ECS;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Ui.Systems.Input;

/// <summary>
/// The primary press as the input system delivered it (<see cref="PointerDown"/> on the store's pointer), for a system
/// that reads the raw pointer: its press then agrees with <see cref="Core.Pressed"/>, which already knows what
/// the GPU found under it.
/// </summary>
public struct DeliveredPress
{
    private Entity _pointer;
    private bool _held;

    /// <summary>True on the update a press arrives, with where the button went down.</summary>
    public bool Took(EntityStore store, out Vector2 at)
    {
        if (_pointer.IsNull)
            _pointer = UiPointerEntity.Find(store);

        PointerDown down = default;
        bool held = !_pointer.IsNull && _pointer.TryGetComponent(out down);
        bool took = held && !_held;
        _held = held;
        at = down.At;
        return took;
    }
}
