using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// Drags split bars (<see cref="UiSplit"/>): a press on one takes it, and until the button is up the pointer's travel
/// along the stack sizes the sibling it holds, kept inside its least and the room the stack's growing siblings leave.
/// A double press puts the default size back. The bar is lit while the pointer is over it or holds it.
/// </summary>
public sealed class UiSplitSystem(IPointerInputSource pointer) : QuerySystem<UiSplit>
{
    /// <summary>Two presses on one bar this close together (seconds) are a double press.</summary>
    private const float DoublePress = 0.35f;

    private Entity _held, _lit, _lastPressed;
    private float _from, _start, _room, _sinceLast = float.MaxValue;
    private bool _wasPressed;

    protected override void OnUpdate()
    {
        PointerInput input = pointer.Read();
        bool pressed = input.Pressed && !_wasPressed;
        _wasPressed = input.Pressed;
        _sinceLast += Tick.deltaTime;

        if (!_held.IsNull)
        {
            if (input.Pressed)
                Drag(_held, input.Position);
            else
                LetGo();
            return;
        }

        Entity over = Query.EachEntity(new Over(Query.Store, input.Position)).Found;
        Light(over);
        if (!pressed || over.IsNull)
            return;

        if (over == _lastPressed && _sinceLast < DoublePress)
        {
            _lastPressed = default;
            PutBack(over);
            return;
        }

        _lastPressed = over;
        _sinceLast = 0;
        Take(over, input.Position);
    }

    private void Take(Entity bar, Vector2 pointer)
    {
        Entity sized = Sized(bar);
        if (sized.IsNull)
            return;
        bool across = Across(bar);
        _held = bar;
        _from = across ? pointer.X : pointer.Y;
        _start = UiLayout.IsHidden(sized) ? 0 : Along(UiLayout.Box(sized).Size, across);
        // What the stack's growing children have between them, which the sized one may take down to their least.
        _room = 0;
        foreach (Entity child in bar.Parent.ChildEntities)
        {
            if (child != sized && child.Enabled && child.TryGetComponent(out UiFlex flex) && flex.Grow > 0)
                _room += Along(UiLayout.Box(child).Size, across);
        }
    }

    private void Drag(Entity bar, Vector2 pointer)
    {
        UiSplit split = bar.GetComponent<UiSplit>();
        bool across = Across(bar);
        float travel = (across ? pointer.X : pointer.Y) - _from;
        float wanted = _start + (bar.Tags.Has<ResizesNext>() ? -travel : travel);
        float most = MathF.Max(split.Min, _start + _room - split.Rest);
        Entity sized = Sized(bar);
        bool fold = split.Folds && wanted < split.Min / 2;
        if (fold != UiLayout.IsHidden(sized))
            UiLayout.SetHidden(sized, fold);
        if (!fold)
            Size(sized, MathF.Round(Math.Clamp(wanted, split.Min, most)), across);
    }

    private void LetGo()
    {
        Entity bar = _held;
        _held = default;
        Entity sized = Sized(bar);
        bool folded = UiLayout.IsHidden(sized);
        bar.EmitSignal(new SplitMoved(folded ? 0 : Along(UiLayout.Box(sized).Size, Across(bar)), folded));
    }

    private void PutBack(Entity bar)
    {
        UiSplit split = bar.GetComponent<UiSplit>();
        Entity sized = Sized(bar);
        if (sized.IsNull)
            return;
        UiLayout.SetHidden(sized, false);
        Size(sized, split.Default, Across(bar));
        bar.EmitSignal(new SplitMoved(split.Default, false));
    }

    private static void Size(Entity sized, float size, bool across)
    {
        UiNode node = UiNode.Wrap(sized);
        if (across)
            node.Width(size);
        else
            node.Height(size);
    }

    private void Light(Entity over)
    {
        if (over == _lit)
            return;
        if (!_lit.IsNull)
            UiNode.Wrap(_lit).Fill(UiRole.EdgeSubtle);
        _lit = over;
        if (!over.IsNull)
            UiNode.Wrap(over).Fill(UiRole.Accent);
    }

    /// <summary>The sibling a bar sizes: the one before it, or after it with <see cref="ResizesNext"/>; null at either end.</summary>
    private static Entity Sized(Entity bar)
    {
        Entity parent = bar.Parent;
        if (parent.IsNull)
            return default;
        int at = parent.GetChildIndex(bar) + (bar.Tags.Has<ResizesNext>() ? 1 : -1);
        return at >= 0 && at < parent.ChildCount ? parent.ChildEntities[at] : default;
    }

    private static bool Across(Entity bar) => bar.Parent.GetComponent<UiContainer>().Direction == StackDirection.Horizontal;

    private static float Along(Vector2 size, bool across) => across ? size.X : size.Y;

    /// <summary>The shown bar the pointer is over.</summary>
    private struct Over(EntityStore store, Vector2 pointer) : IEachEntity<UiSplit>
    {
        public Entity Found;

        public void Execute(ref UiSplit split, int id)
        {
            Entity entity = store.GetEntityById(id);
            if (entity.Enabled && PointerIn.IsOver(entity, pointer))
                Found = entity;
        }
    }
}
