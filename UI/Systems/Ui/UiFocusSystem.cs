using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// Keyboard focus for ECS controls: Tab/Shift+Tab to move, Enter to activate,
/// pointer clicks to focus, and a four-edge ring around the focused control.
/// Disabled and clipped-out controls are skipped. Space is deliberately left
/// alone so game shortcuts keep working while a control has focus.
/// The ring is a keyboard affordance only: a pointer gives focus without it,
/// and pressing a control that already has focus dismisses it.
/// While a text editor has focus Tab and Enter are its own (indent, new line),
/// so neither moves focus nor presses anything.
/// </summary>
public sealed class UiFocusSystem : QuerySystem<Laid, Drawable>
{
    private readonly EntityStore _entities;
    private readonly IPointerInputSource _pointer;
    private readonly IKeyboardState? _keyboard;
    private readonly Vector2 _screen;
    private readonly UiFocusRing _ring;
    private readonly ArchetypeQuery _typing;
    private readonly ArchetypeQuery<Laid, Drawable> _pressed;
    private readonly List<FocusTarget> _focusables = [];

    private Entity _focused;
    private bool _keyboardFocus;
    private bool _wasPressed;
    private bool _tabHeld;
    private bool _activateHeld;
    private bool _pressSeen;
    private int _syntheticId;

    public UiFocusSystem(
        EntityStore entities,
        IPointerInputSource pointer,
        IKeyboardState? keyboard,
        IVisualItemFactory visuals,
        Vector2 screen = default)
    {
        _entities = entities;
        _pointer = pointer;
        _keyboard = keyboard;
        _screen = screen;
        Filter.AllTags(Tags.Get<TakesInput>());

        _ring = new UiFocusRing(entities, visuals);
        _typing = entities.Query().AllTags(Tags.Get<TextEditorFocused>());
        _pressed = entities.Query<Laid, Drawable>().AllTags(Tags.Get<TakesInput, Pressed>());
    }

    protected override void OnUpdate()
    {
        CommandBuffer buffer = CommandBuffer;
        PointerInput input = _pointer.Read();
        RemoveSynthetic(input);
        if (!_focused.IsNull)
            _focused = _entities.GetEntityById(_focused.Id);

        if (!_focused.IsNull && !IsVisible(_focused))
            ClearFocus(buffer);

        HandlePointer(input, buffer);
        HandleKeys(input, buffer);
        UpdateRing(buffer);
    }

    private List<FocusTarget> Collect()
    {
        _focusables.Clear();
        Query.EachEntity(new CollectTargets(this, _entities, _focusables));
        _focusables.Sort(static (left, right) =>
        {
            int layer = right.Layer.CompareTo(left.Layer);
            if (layer != 0)
                return layer;
            int y = left.Center.Y.CompareTo(right.Center.Y);
            if (y != 0)
                return y;
            int x = left.Center.X.CompareTo(right.Center.X);
            return x != 0 ? x : left.Entity.Id.CompareTo(right.Entity.Id);
        });
        return _focusables;
    }

    private static bool IsFocusable(Entity entity)
    {
        if (entity.Tags.Has<UiDisabled>())
            return false;

        return entity.Tags.Has<ButtonVisual>() ||
               entity.HasComponent<TextField>() ||
               entity.HasComponent<Toggle>() ||
               entity.HasComponent<Dropdown>() ||
               entity.HasComponent<UiSlider>() ||
               entity.HasComponent<UiWheel>();
    }

    private bool IsVisible(Entity entity)
    {
        if (!entity.Enabled ||
            entity.Tags.Has<UiDisabled>() ||
            !entity.HasComponent<Laid>())
        {
            return false;
        }

        Rect2 bounds = UiLayout.Box(entity);
        if (bounds.Size.X <= 0 || bounds.Size.Y <= 0)
            return false;

        if (_screen != Vector2.Zero && !bounds.Intersects(new Rect2(Vector2.Zero, _screen)))
            return false;

        for (Entity parent = entity.Parent; !parent.IsNull; parent = parent.Parent)
        {
            if (!parent.TryGetComponent(out UiContainer container) || !container.Clip || !parent.HasComponent<Laid>())
                continue;

            if (!UiLayout.Box(parent).Intersects(bounds))
                return false;
        }

        return true;
    }

    private void HandlePointer(
        PointerInput input,
        CommandBuffer buffer)
    {
        if (!input.Pressed)
        {
            _wasPressed = false;
            _pressSeen = false;
            return;
        }

        bool firstPressFrame = !_wasPressed;
        _wasPressed = true;

        if (_pressed.Count > 0)
        {
            Entity hit = _pressed.EachEntity(new BestPressed(this, _entities)).Best;
            if (!hit.IsNull)
            {
                SetFocus(hit, buffer, keyboard: false);
                _pressSeen = true;
                return;
            }
        }

        // InputSystem writes its Pressed tag at the end of its update, so the
        // first frame of a press may not have one yet. Wait one frame before
        // deciding the press landed on empty space.
        if (firstPressFrame || _pressSeen)
            return;

        ClearFocus(buffer);
        _pressSeen = true;
    }

    private void HandleKeys(
        PointerInput input,
        CommandBuffer buffer)
    {
        if (_keyboard is null)
            return;
        if (_typing.Count > 0)
        {
            // Held through the editor's keys, so letting go there doesn't count as a fresh press here.
            _tabHeld = _keyboard.IsPressed(Key.Tab);
            _activateHeld = _keyboard.IsPressed(Key.Enter) || _keyboard.IsPressed(Key.KpEnter);
            return;
        }

        bool tab = _keyboard.IsPressed(Key.Tab);
        if (tab && !_tabHeld)
            MoveFocus(Collect(), _keyboard.IsPressed(Key.Shift), buffer);
        _tabHeld = tab;

        bool activate = _keyboard.IsPressed(Key.Enter) ||
                        _keyboard.IsPressed(Key.KpEnter);
        if (activate && !_activateHeld && !input.Pressed &&
            !_focused.IsNull && !_focused.Tags.Has<UiDisabled>() &&
            Activate(_focused))
        {
            _syntheticId = _focused.Id;
            _focused = _entities.GetEntityById(_focused.Id);
        }
        _activateHeld = activate;
    }

    private void MoveFocus(
        List<FocusTarget> focusables,
        bool backwards,
        CommandBuffer buffer)
    {
        if (focusables.Count == 0)
        {
            ClearFocus(buffer);
            return;
        }

        int current = -1;
        for (int i = 0; i < focusables.Count; i++)
        {
            if (focusables[i].Entity.Id == _focused.Id)
            {
                current = i;
                break;
            }
        }

        int next = current < 0
            ? (backwards ? focusables.Count - 1 : 0)
            : (current + (backwards ? -1 : 1) + focusables.Count) % focusables.Count;
        SetFocus(focusables[next].Entity, buffer, keyboard: true);
    }

    private static bool Activate(Entity entity)
    {
        if (entity.HasComponent<TextField>() ||
            entity.Tags.Has<Pressed>())
        {
            return false;
        }

        bool activatable =
            entity.Tags.Has<ButtonVisual>() ||
            entity.HasComponent<Toggle>() ||
            entity.HasComponent<Dropdown>();
        if (!activatable)
            return false;

        entity.AddTag<Pressed>();
        return true;
    }

    private void SetFocus(Entity entity, CommandBuffer buffer, bool keyboard)
    {
        if (entity.Id == _focused.Id)
        {
            _keyboardFocus = keyboard;
            return;
        }

        if (!_focused.IsNull)
        {
            buffer.RemoveTag<Focused>(_focused.Id);
            buffer.RemoveTag<TextFieldFocused>(_focused.Id);
        }

        _focused = entity;
        _keyboardFocus = keyboard;
        if (entity.IsNull)
            return;

        buffer.AddTag<Focused>(entity.Id);
        if (entity.HasComponent<TextField>())
        {
            buffer.AddTag<TextFieldFocused>(entity.Id);
            foreach (Entity editor in _typing.ToEntityList())
                buffer.RemoveTag<TextEditorFocused>(editor.Id);
        }
    }

    private void ClearFocus(CommandBuffer buffer)
    {
        if (_focused.IsNull)
            return;

        buffer.RemoveTag<Focused>(_focused.Id);
        buffer.RemoveTag<TextFieldFocused>(_focused.Id);
        _focused = default;
        _keyboardFocus = false;
    }

    private void RemoveSynthetic(PointerInput input)
    {
        if (_syntheticId == 0 || input.Pressed)
            return;

        Entity synthetic = _entities.GetEntityById(_syntheticId);
        if (!synthetic.IsNull && synthetic.Tags.Has<Pressed>())
            synthetic.RemoveTag<Pressed>();
        _syntheticId = 0;
    }

    /// <summary>The focus ring's four edge entities.</summary>
    public IReadOnlyList<Entity> RingEdges => _ring.Edges;

    private void UpdateRing(CommandBuffer buffer)
    {
        if (_focused.IsNull || !_keyboardFocus || !IsVisible(_focused))
            _ring.Hide(buffer);
        else
            _ring.Show(_focused, buffer);
    }

    private readonly record struct FocusTarget(
        Entity Entity,
        int Layer,
        Vector2 Center);

    private readonly record struct CollectTargets(UiFocusSystem System, EntityStore Store, List<FocusTarget> Into)
        : IEachEntity<Laid, Drawable>
    {
        public void Execute(ref Laid laid, ref Drawable drawable, int id)
        {
            Entity entity = Store.GetEntityById(id);
            if (!IsFocusable(entity) || !System.IsVisible(entity))
                return;
            Rect2 bounds = UiLayout.Box(entity);
            Into.Add(new FocusTarget(entity, drawable.ZIndex, bounds.GetCenter()));
        }
    }

    private struct BestPressed(UiFocusSystem system, EntityStore store) : IEachEntity<Laid, Drawable>
    {
        public Entity Best;
        private int _bestLayer;
        private Vector2 _bestCenter;

        public void Execute(ref Laid laid, ref Drawable drawable, int id)
        {
            Entity entity = store.GetEntityById(id);
            if (!IsFocusable(entity) || !system.IsVisible(entity))
                return;

            Vector2 center = UiLayout.Box(entity).GetCenter();
            if (Best.IsNull || IsEarlier(drawable.ZIndex, center, id))
            {
                Best = entity;
                _bestLayer = drawable.ZIndex;
                _bestCenter = center;
            }
        }

        private readonly bool IsEarlier(int layer, Vector2 center, int id)
        {
            if (layer != _bestLayer)
                return layer > _bestLayer;
            if (center.Y != _bestCenter.Y)
                return center.Y < _bestCenter.Y;
            if (center.X != _bestCenter.X)
                return center.X < _bestCenter.X;
            return id < Best.Id;
        }
    }
}
