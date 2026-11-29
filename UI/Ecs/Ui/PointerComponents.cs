using Friflo.Engine.ECS;
using Xanadu.Core;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// The pointer: one entity a store, with its <see cref="Position"/> in the design space and, while it is over
/// something that takes input, a <see cref="PointerTarget"/>. The input system moves it; the GPU says what it is over.
/// </summary>
public struct UiPointer : ITag;

/// <summary>
/// What the pointer is over: the topmost entity taking input under it, as the canvas stack's hit test found it on the
/// GPU (Docs/render-graph.md "UI layout and hits on the GPU"), read back a few frames late.
/// </summary>
public struct PointerTarget(Entity target) : ILinkComponent
{
    public Entity Target = target;

    public readonly Entity GetIndexedValue() => Target;
}

/// <summary>
/// Where the pointer was when the GPU last tested it: <see cref="PointerTarget"/> is the answer for this place. A press
/// waits until the answer is about where it went down.
/// </summary>
public struct PointerTested(Vector2 at) : IComponent
{
    public Vector2 At = at;
}

/// <summary>
/// The primary button is down, as the input system delivered it: once the GPU answered for <see cref="At"/>, where it
/// went down. Readers of the raw pointer (a text editor) take their press from this, so they agree with
/// <see cref="Pressed"/>.
/// </summary>
public struct PointerDown(Vector2 at) : IComponent
{
    public Vector2 At = at;
}

/// <summary>How many times the pointer's primary button has gone down, on its entity.</summary>
public struct PointerPresses(uint count) : IComponent
{
    public uint Count = count;
}

/// <summary>Finds a store's pointer entity, made the first time it's asked for.</summary>
public static class UiPointerEntity
{
    /// <summary>The store's pointer, or null when nothing has made it yet.</summary>
    public static Entity Find(EntityStore store)
    {
        foreach (Entity pointer in store.Query().AllTags(Tags.Get<UiPointer>()).WithDisabled().ToEntityList())
            return pointer;
        return default;
    }

    public static Entity Of(EntityStore store)
    {
        Entity pointer = Find(store);
        return pointer.IsNull ? store.CreateEntity(new Position(Vector2.Zero), Tags.Get<UiPointer>()) : pointer;
    }

    /// <summary>
    /// What the GPU found under the pointer when it was at <paramref name="tested"/>: <paramref name="target"/>, or
    /// nothing. The target link changes only when it moves.
    /// </summary>
    public static void Aim(Entity pointer, Entity target, Vector2 tested)
    {
        if (pointer.TryGetComponent(out PointerTested _))
            pointer.GetComponent<PointerTested>().At = tested;
        else
            pointer.AddComponent(new PointerTested(tested));

        bool has = pointer.TryGetComponent(out PointerTarget was);
        if (target.IsNull)
        {
            if (has)
                pointer.RemoveComponent<PointerTarget>();
            return;
        }

        if (!has || was.Target != target)
            pointer.AddComponent(new PointerTarget(target));
    }
}
