module learn.fields;
using ui.ui2d as ui;
using ui.field as field;
using ui.number as number;
using ui.menu as menu;
using ui.field_menu as fieldMenu;
using ui.theme;
using engine.text as text;

// Text field example: a form with two text fields, two number fields and a button. Tab moves between them,
// and the right button opens a menu on a field.

singleton Window : ui.Column { ui.Box(float2(360, 0), 16); ui.Stack(ui.Vertical, 10); ui.Style(ThemeSurface, ThemeText, 8); ui.Position(float2(780, 360)); }
singleton NameField : field.TextField { }
singleton NoteField : field.TextField { }
singleton NamePlaceholder : field.Placeholder { text.makeText("Name", 14); }
singleton NotePlaceholder : field.Placeholder { text.makeText("Note", 14); }
singleton Sizes : ui.Row { ui.Stack(ui.Horizontal, 10); }
singleton WidthField : number.NumberField { number.Number(640, 1, 0, 4096, 0); ui.Grow(1); }
singleton ScaleField : number.NumberField { number.Number(1.5); ui.Grow(1); }
singleton ClearButton : ui.Button { ui.buttonText("Clear"); }
singleton Result : ui.Label { ui.Style(ThemeNone, ThemeTextDim, 0); ui.Box(float2(0, 20)); ui.ClipText; }

void Start()
{
    cmd.AddChild(Window, NameField);
    cmd.AddChild(NameField, NamePlaceholder);
    cmd.AddChild(Window, NoteField);
    cmd.AddChild(NoteField, NotePlaceholder);
    cmd.AddChild(Window, Sizes);
    cmd.AddChild(Sizes, WidthField);
    cmd.AddChild(Sizes, ScaleField);
    cmd.AddChild(Window, ClearButton);
    cmd.AddChild(Window, Result);
}

void Frame()
{
    ui.HandleInput();
    menu.HandleInput();
    fieldMenu.HandleInput();
    field.HandleInput();
    number.HandleInput();
    ClearFields();
    UpdateResult();
    number.Layout();
    ui.Layout();
}

void ClearFields()
{
    if (ui.PointerState.clicked != ClearButton) return;
    text.setText(NameField, "");
    text.setText(NoteField, "");
}

/// Shows what was edited last.
void UpdateResult()
{
    if (field.FieldState.edited != ENTITY_NONE) {
        text.Text t = Result.Text, edited = get<text.Text>(field.FieldState.edited);
        text.textClear(t);
        if (field.FieldState.done != 0) text.textAdd(t, "Done: "); else text.textAdd(t, "Typing: ");
        for (uint i = 0; i < edited.count; i++) text.textAddChar(t, text.textGetChar(edited, i));
        Result.Text = t;
    }
    if (number.NumberState.changed != ENTITY_NONE) {
        text.Text t = Result.Text;
        text.textClear(t);
        if (number.NumberState.done != 0) text.textAdd(t, "Number: "); else text.textAdd(t, "Dragging: ");
        text.textAddFixed(t, get<number.Number>(number.NumberState.changed).value, 2);
        Result.Text = t;
    }
}
