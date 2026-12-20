module ui.number;
using engine.input;
using engine.text as text;
using ui.ui2d as ui;
using ui.field as fields;
using ui.theme;

// Number fields. Drag one left or right to change its number: Shift makes it 10 times slower, Ctrl 10 times faster. Click it
// to type a number.
//
//     void Frame() { ui.HandleInput(); fields.HandleInput(); numbers.HandleInput(); HandleNumbers(); numbers.Layout(); ui.Layout(); }
//     void HandleNumbers(SpeedField, numbers.Changed[] changes, in numbers.Number n) { … }

/// `value` can be set at any time. `step` is the change per pixel of dragging, or a
/// thousandth of the number if that is more.
public component Number { float value; float step = 0.01; float minimum = -1e30; float maximum = 1e30; uint decimals = 2; }

public prefab NumberField : fields.TextField { Number; ui.FocusOnClick; fields.FieldSettings(24, fields.NumberCharacters); ui.Box(float2(72, 26), 8); }

/// The user changed a number. `done` is 0 during a drag and 1 at its end, and 1 when a number is typed.
public event Changed { Entity field; uint done; }

/// `changed` and `done` have the same information as this frame's Changed event, for systems that run once.
public singleton NumberState {
    Entity changed;
    uint done;
    Entity dragged;
    float exact;        // the dragged number before rounding
}

/// Updates numbers from typing and dragging. Call it after fields.HandleInput.
public void HandleInput() { EditNumbers(); }
/// Writes each number to its field's text. Call it before ui.Layout.
public void Layout() { UpdateNumberTexts(); }

void EditNumbers()
{
    NumberState.changed = ENTITY_NONE;
    NumberState.done = 0;
    if (fields.FieldState.done != 0 && has<Number>(fields.FieldState.edited)) {
        float value;
        if (parseNumber(at<text.Text>(fields.FieldState.edited), value)) setNumber(fields.FieldState.edited, value, 1);
    }

    Entity e = ui.PointerState.active;
    if (NumberState.dragged.id != ENTITY_NONE.id && NumberState.dragged.id != e.id) {
        if (has<Number>(NumberState.dragged)) setNumber(NumberState.dragged, get<Number>(NumberState.dragged).value, 1);
        NumberState.dragged = ENTITY_NONE;
    }
    if (!has<Number>(e) || fields.FieldState.field.id == e.id || ui.PointerState.wasDragged == 0 || (Pointer.held & 1) == 0) return;
    Number n = get<Number>(e);
    if (NumberState.dragged.id != e.id) { NumberState.dragged = e; NumberState.exact = n.value; }
    if (Pointer.moved.x == 0) return;
    float speed = keyHeld(KeyLeftShift) || keyHeld(KeyRightShift) ? 0.1 : keyHeld(KeyLeftCtrl) || keyHeld(KeyRightCtrl) ? 10 : 1;
    NumberState.exact = clamp(NumberState.exact + Pointer.moved.x * speed * max(n.step, 0.001 * abs(NumberState.exact)), n.minimum, n.maximum);
    setNumber(e, NumberState.exact, 0);
}

void setNumber(Entity e, float value, uint done)
{
    Number* n = at<Number>(e);
    float scale = pow(10, float(n->decimals));
    n->value = clamp(round(value * scale) / scale, n->minimum, n->maximum);
    NumberState.changed = e;
    NumberState.done = done;
    cmd.Emit(Changed(e, done));
}

/// Reads a decimal number. Returns false, and leaves `value` at 0, if the text isn't one.
bool parseNumber(text.Text* line, out float value)
{
    text.Text t = *line;
    float sign = 1, whole = 0, scale = 1;
    bool point = false, digits = false;
    value = 0;
    for (uint i = 0; i < t.count; i++) {
        uint c = text.textGetChar(t, i);
        if (i == 0 && (c == 45 || c == 43)) { sign = c == 45 ? -1 : 1; continue; }
        if (c == 46 && !point) { point = true; continue; }
        if (c < 48 || c > 57) return false;
        digits = true;
        whole = whole * 10 + float(c - 48);
        if (point) scale *= 10;
    }
    value = sign * whole / scale;
    return digits;
}

void UpdateNumberTexts(Entity e, ref text.Text t, in Number n)
{
    if (fields.FieldState.field.id == e.id) return;
    text.textClear(t);
    text.textAddFixed(t, n.value, n.decimals);
}
