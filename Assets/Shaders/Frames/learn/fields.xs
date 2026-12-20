module learn.fields;
using ui.ui2d as ui;
using ui.field as fields;
using ui.number as numbers;
using ui.menu as menu;
using ui.field_menu as fieldMenu;
using ui.theme;
using engine.text as text;

// Text field example: a form with two text fields, two number fields and a button. Tab moves between them,
// and the right button opens a menu on a field.

singleton Window : ui.Column { ui.Box(float2(360, 0), 16); ui.Stack(ui.Vertical, 10); ui.Style(ThemeSurface, ThemeText, 8); ui.Position(float2(780, 360)); }
singleton NameField : fields.TextField { }
singleton NoteField : fields.TextField { }
singleton NamePlaceholder : fields.Placeholder { text.makeText("Name", 14); }
singleton NotePlaceholder : fields.Placeholder { text.makeText("Note", 14); }
singleton Sizes : ui.Row { ui.Stack(ui.Horizontal, 10); }
singleton WidthField : numbers.NumberField { numbers.Number(640, 1, 0, 4096, 0); ui.Grow(1); }
singleton ScaleField : numbers.NumberField { numbers.Number(1.5); ui.Grow(1); }
singleton ClearButton : ui.Button { ui.buttonText("Clear"); }
singleton Result : ui.Label { ui.Style(ThemeNone, ThemeTextDim, 0); ui.Box(float2(0, 20)); ui.ClipText; }

void Start() { BuildWindow(); }

void Frame()
{
    ui.HandleInput();
    menu.HandleInput();
    fieldMenu.HandleInput();
    fields.HandleInput();
    numbers.HandleInput();
    ClearFields();
    UpdateResult();
    numbers.Layout();
    ui.Layout();
}

void BuildWindow()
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

void ClearFields()
{
    if (ui.PointerState.clicked.id != ClearButton.id) return;
    text.textClear(*at<text.Text>(NameField));
    text.textClear(*at<text.Text>(NoteField));
}

/// Shows what was edited last.
void UpdateResult()
{
    text.Text* line = at<text.Text>(Result);
    if (fields.FieldState.edited.id != ENTITY_NONE.id) {
        text.Text t = *line, edited = get<text.Text>(fields.FieldState.edited);
        text.textClear(t);
        if (fields.FieldState.done != 0) text.textAdd(t, "Done: "); else text.textAdd(t, "Typing: ");
        for (uint i = 0; i < edited.count; i++) text.textAddChar(t, text.textGetChar(edited, i));
        *line = t;
    }
    if (numbers.NumberState.changed.id != ENTITY_NONE.id) {
        text.Text t = *line;
        text.textClear(t);
        if (numbers.NumberState.done != 0) text.textAdd(t, "Number: "); else text.textAdd(t, "Dragging: ");
        text.textAddFixed(t, get<numbers.Number>(numbers.NumberState.changed).value, 2);
        *line = t;
    }
}
