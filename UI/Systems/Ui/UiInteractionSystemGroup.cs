using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>Generic pointer, right-click menu, focus, toggle, dropdown, wheel, button, grip, split and tooltip interaction.</summary>
public sealed class UiInteractionSystemGroup : SystemGroup
{
    public UiInteractionSystemGroup(
        EntityStore entities,
        IPointerInputSource pointer,
        ScrollSystem scroll,
        IKeyboardState? keyboard = null,
        IVisualItemFactory? visuals = null,
        Vector2 screen = default,
        bool focus = true,
        bool tooltips = true) : base("UiInteraction")
    {
        visuals ??= HostPlatform.Visuals;
        keyboard ??= HostPlatform.Keyboard;

        Add(new InputSystem(pointer));
        Add(new PointerAtSystem(pointer));
        Add(new UiContextMenuSystem(entities, pointer, keyboard, visuals, screen));
        if (focus)
            Add(new UiFocusSystem(entities, pointer, keyboard, visuals, screen));
        Add(new UiWheelSystem(entities, pointer));
        Add(new UiDropdownSystem(entities));
        Add(new UiTreeSystem());
        Add(new UiCollapsibleSystem());
        Add(new TextFieldFocusSystem());
        Add(new TextFieldDoubleClickSystem());
        Add(new TextFieldSystem());
        Add(scroll);
        Add(new PanZoomSystem(pointer));
        Add(new ToggleSystem());
        Add(new UiTabSystem());
        Add(new UiTabbedPickerSystem());
        Add(new UiSliderSystem(pointer));
        Add(new UiColorPickerSystem(pointer));
        Add(new UiColorDragSystem(entities, pointer, visuals));
        Add(new UiColorFieldSystem());
        Add(new UiValueFieldSystem(pointer));
        Add(new UiGripSystem(pointer));
        Add(new UiSplitSystem(pointer));
        if (tooltips)
            Add(new UiTooltipSystem(entities, pointer, visuals, screen));
    }
}
