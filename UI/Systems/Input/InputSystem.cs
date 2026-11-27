using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Input;

/// <summary>
/// Moves the store's pointer (<see cref="UiPointer"/>) and tags what it is over with <see cref="Pressed"/> while the
/// pointer is down, and with <see cref="SecondaryPressed"/> while the right button is. What it is over comes from the
/// GPU: the canvas stack hit-tests every <see cref="TakesInput"/> slot in paint order and the resident sync points
/// the pointer's <see cref="PointerTarget"/> at the topmost, a few frames late.
/// </summary>
public sealed class InputSystem : QuerySystem<Position>
{
    private readonly IPointerInputSource _source;
    private Entity _pointer;
    private readonly Queue<Edge> _edges = new();
    private int _waited;

    private Entity? _pressed;
    private Entity? _secondary;
    private Entity? _hovered;
    private bool _wasPressed;
    private bool _wasSecondary;

    public InputSystem(IPointerInputSource source)
    {
        _source = source;
        Filter.AllTags(Tags.Get<UiPointer>());
    }

    protected override void OnUpdate()
    {
        if (_pointer.IsNull)
            _pointer = UiPointerEntity.Of(Query.Store);

        PointerInput input = _source.Read();
        _pointer.GetComponent<Position>().Value = input.Position;
        Entity? target = _pointer.TryGetComponent(out PointerTarget over) && Takes(over.Target) ? over.Target : null;

        CommandBuffer buffer = CommandBuffer;

        Entity? hoverTarget = target is { } hoverCandidate &&
                              (hoverCandidate.Tags.Has<ButtonVisual>() ||
                               hoverCandidate.HasComponent<UiTooltip>())
            ? hoverCandidate
            : null;

        if (_hovered is { } previous &&
            (!hoverTarget.HasValue ||
             previous.Id != hoverTarget.Value.Id))
        {
            if (!previous.IsNull)
                buffer.RemoveTag<Hovered>(previous.Id);

            _hovered = null;
        }

        if (hoverTarget is { } hover &&
            (!_hovered.HasValue || _hovered.Value.Id != hover.Id))
        {
            buffer.AddTag<Hovered>(hover.Id);
            _hovered = hover;
        }

        if (input.Pressed != _wasPressed)
            _edges.Enqueue(new Edge(Secondary: false, input.Pressed, input.Position));
        if (input.SecondaryPressed != _wasSecondary)
            _edges.Enqueue(new Edge(Secondary: true, input.SecondaryPressed, input.Position));
        _wasPressed = input.Pressed;
        _wasSecondary = input.SecondaryPressed;
        Deliver(target);
    }

    /// <summary>
    /// The button edges in the order they came. A press waits for the GPU's answer about the place it went down (a
    /// pointer that jumped and pressed in one frame would otherwise land on what was under it before); a release
    /// waits behind it. After <see cref="MostWait"/> updates with no answer (nothing drawn), the latest one does.
    /// </summary>
    private void Deliver(Entity? target)
    {
        while (_edges.TryPeek(out Edge edge))
        {
            if (edge.Down)
            {
                bool answered = _pointer.TryGetComponent(out PointerTested tested) && tested.At == edge.At;
                if (!answered && ++_waited < MostWait)
                    return;

                // Added at once, not through the command buffer: the dropdown and scene systems later in this frame
                // must see the same press, and the buffer is not flushed until the group ends.
                if (edge.Secondary)
                {
                    Release(ref _secondary);
                    if (target is { } secondary)
                    {
                        secondary.AddTag<SecondaryPressed>();
                        _secondary = secondary;
                    }
                }
                else
                {
                    ReleasePressed();
                    _pointer.AddComponent(new PointerDown(edge.At));
                    if (target is { } pressed)
                    {
                        pressed.AddTag<Pressed>();
                        _pressed = pressed;
                    }
                }
            }
            else if (edge.Secondary)
                Release(ref _secondary);
            else
            {
                ReleasePressed();
                if (_pointer.HasComponent<PointerDown>())
                    _pointer.RemoveComponent<PointerDown>();
            }

            _waited = 0;
            _edges.Dequeue();
            // A press and its release in one frame: the press shows for this frame, the release goes next.
            if (edge.Down)
                return;
        }
    }

    private const int MostWait = 30;

    private readonly record struct Edge(bool Secondary, bool Down, Vector2 At);

    /// <summary>
    /// Whether this frame's press went to something other than <paramref name="entity"/>, what holds it or what it
    /// holds: a control over it (a menu's entry), so a reader of the raw pointer such as a text editor leaves it alone.
    /// Called on a press only: the press can land on a control that hides itself that frame, so hidden ones count.
    /// </summary>
    public static bool PressedElsewhere(Entity entity)
    {
        foreach (Entity pressed in entity.Store.Query().AllTags(Tags.Get<Pressed>()).WithDisabled().ToEntityList())
        {
            if (!Holds(pressed, entity) && !Holds(entity, pressed))
                return true;
        }

        return false;
    }

    private static bool Holds(Entity outer, Entity inner)
    {
        for (Entity at = inner; !at.IsNull; at = at.Parent)
        {
            if (at.Id == outer.Id)
                return true;
        }

        return false;
    }

    private static void Release(ref Entity? held)
    {
        if (held is { IsNull: false } entity)
            entity.RemoveTag<SecondaryPressed>();
        held = null;
    }

    /// <summary>True when a clipping ancestor hides the point, e.g. scrolled-out rows.</summary>
    public static bool IsClippedOut(Entity entity, Vector2 point)
    {
        for (Entity parent = entity.Parent; !parent.IsNull; parent = parent.Parent)
        {
            if (!parent.TryGetComponent(out UiContainer container) || !container.Clip ||
                !parent.TryGetComponent(out Rectangle rect) ||
                !parent.TryGetComponent(out Position position))
            {
                continue;
            }

            Vector2 world = UiTransform.ShownPosition(parent, position.Value);
            if (!new Rect2(world + rect.Bounds.Position, rect.Bounds.Size).HasPoint(point))
                return true;
        }

        return false;
    }

    /// <summary>Whether the target the GPU named still takes input: it may have gone, hidden or greyed out since.</summary>
    private static bool Takes(Entity target) =>
        !target.IsNull && target.Enabled && target.Tags.Has<TakesInput>() && !target.Tags.Has<UiDisabled>();

    private void ReleasePressed()
    {
        if (_pressed is not { } pressed || pressed.IsNull)
        {
            _pressed = null;
            return;
        }

        pressed.RemoveTag<Pressed>();
        _pressed = null;
    }
}
