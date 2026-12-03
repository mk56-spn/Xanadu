using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;
using Color = Xanadu.Core.Maths.Color;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>Pointer interaction and display updates for ECS colour pickers.</summary>
public sealed class UiColorPickerSystem(IPointerInputSource pointer) : QuerySystem<UiColorPicker, Position>
{
    private enum Region
    {
        None,
        Square,
        Hue,
        Alpha,
    }

    private readonly List<Entity> _pickers = [];
    private Entity _dragged;
    private Region _region;
    private bool _wasPressed;

    protected override void OnUpdate()
    {
        PointerInput input = pointer.Read();
        if (!input.Pressed)
        {
            _dragged = default;
            _region = Region.None;
        }

        bool pressStarted = input.Pressed && !_wasPressed;
        _wasPressed = input.Pressed;

        // Showing a picker tags entities, which a running query forbids.
        _pickers.Clear();
        Query.EachEntity(new CollectPickers(Query.Store, _pickers));

        foreach (Entity entity in _pickers)
        {
            ref UiColorPicker picker = ref entity.GetComponent<UiColorPicker>();

            // A part scrolled out of its panel isn't over the pointer (PointerIn), so it takes no press meant for what is there now.
            if (pressStarted && _dragged.IsNull && !UiInputHit.IsOccluded(Query.Store, entity))
                Grab(entity, picker, input.Position);

            picker.Dragging = _dragged == entity;
            if (picker.Dragging)
                Drag(ref picker, input.Position);

            Refresh(ref picker);
        }
    }

    private void Grab(Entity entity, in UiColorPicker picker, Vector2 point)
    {
        _region = PointerIn.IsOver(picker.Square, point) ? Region.Square
            : PointerIn.IsOver(picker.HueBar, point) ? Region.Hue
            : PointerIn.IsOver(picker.Alpha, point) ? Region.Alpha
            : Region.None;
        if (_region != Region.None)
            _dragged = entity;
    }

    private void Drag(ref UiColorPicker picker, Vector2 point)
    {
        switch (_region)
        {
            case Region.Square:
                Vector2 square = At(picker.Square, point);
                picker.Saturation = square.X;
                picker.Value = 1 - square.Y;
                break;
            case Region.Hue:
                // The bar runs red to red, so the very bottom is the same colour as the top.
                picker.Hue = Math.Min(At(picker.HueBar, point).Y, 0.9999f);
                break;
            case Region.Alpha:
                picker.AlphaValue = At(picker.Alpha, point).X;
                break;
        }
    }

    /// <summary>Where the pointer is across a part, held to it: off the part it is at the nearest edge.</summary>
    private static Vector2 At(Entity part, Vector2 point) =>
        Vector2.Clamp(part.GetComponent<PointerIn>().At(point), Vector2.Zero, Vector2.One);

    private static Vector2 Extent(Entity part) => part.GetComponent<Laid>().Box.Size;

    /// <summary>Puts each cursor where the colour is on its bar; a bar's space is centred on it.</summary>
    private static void Refresh(ref UiColorPicker picker)
    {
        Color color = picker.Color;

        Vector2 square = Extent(picker.Square);
        Place(picker.SvCursor, new Vector2(
            (picker.Saturation - 0.5f) * square.X,
            (0.5f - picker.Value) * square.Y));
        Place(picker.HueCursor, new Vector2(0, (picker.Hue - 0.5f) * Extent(picker.HueBar).Y));

        if (picker.Square.TryGetComponent(out UiMaterial material))
            material.Material.Set("hue", picker.Hue);

        if (!picker.Alpha.IsNull)
        {
            Place(picker.AlphaCursor, new Vector2((picker.AlphaValue - 0.5f) * Extent(picker.Alpha).X, 0));
            SetAlphaRamp(picker.Alpha, color);
        }

        if (!picker.Swatch.IsNull)
            UiText.SetFill(picker.Swatch, color);
        if (!picker.Hex.IsNull)
            SetHex(picker.Hex, color.A < 1 ? "#" + color.ToHtml() : "#" + color.ToHtml(false));
    }

    private static void Place(Entity entity, Vector2 position) => UiLayout.Move(entity, position);

    private static void SetAlphaRamp(Entity entity, Color color)
    {
        ref LinearGradient gradient = ref entity.GetComponent<LinearGradient>();
        Color end = new(color);
        if (gradient.End == end)
            return;

        gradient.Start = new Color(color, 0);
        gradient.End = end;
        entity.AddTag<Dirty>();
    }

    private static void SetHex(Entity entity, string text)
    {
        ref Text current = ref entity.GetComponent<Text>();
        if (current.Value == text)
            return;

        current.Value = text;
        entity.AddTag<Dirty>();
    }

    private readonly record struct CollectPickers(EntityStore Store, List<Entity> Pickers) : IEachEntity<UiColorPicker, Position>
    {
        public void Execute(ref UiColorPicker _, ref Position __, int id) => Pickers.Add(Store.GetEntityById(id));
    }
}
