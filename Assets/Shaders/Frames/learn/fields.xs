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
singleton NamePlaceholder : fields.Placeholder { }
singleton NotePlaceholder : fields.Placeholder { }
singleton Sizes : ui.Row { ui.Stack(ui.Horizontal, 10); }
singleton WidthField : numbers.NumberField { numbers.Number(640, 1, 0, 4096, 0); ui.Grow(1); }
singleton ScaleField : numbers.NumberField { numbers.Number(1.5); ui.Grow(1); }
singleton ClearButton : ui.Button { }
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

void BuildWindow(Window window, NameField nameField, NoteField noteField, NamePlaceholder namePlaceholder, NotePlaceholder notePlaceholder,
    Sizes sizes, WidthField widthField, ScaleField scaleField, ClearButton clearButton, Result result)
{
    cmd.AddChild(window, nameField);
    cmd.AddChild(nameField, namePlaceholder);
    cmd.AddChild(window, noteField);
    cmd.AddChild(noteField, notePlaceholder);
    cmd.AddChild(window, sizes);
    cmd.AddChild(sizes, widthField);
    cmd.AddChild(sizes, scaleField);
    cmd.AddChild(window, clearButton);
    cmd.AddChild(window, result);
    text.textAdd(*at<text.Text>(namePlaceholder), "Name");
    text.textAdd(*at<text.Text>(notePlaceholder), "Note");
    text.textAdd(*at<text.Text>(clearButton), "Clear");
}

void ClearFields(ui.PointerState pointer, ClearButton clearButton, NameField nameField, NoteField noteField)
{
    Entity button = clearButton;
    if (pointer.clicked.id != button.id) return;
    text.textClear(*at<text.Text>(nameField));
    text.textClear(*at<text.Text>(noteField));
}

/// Shows what was edited last.
void UpdateResult(fields.FieldState edit, numbers.NumberState number, Result result)
{
    Entity label = result;
    text.Text* line = at<text.Text>(label);
    if (edit.edited.id != ENTITY_NONE.id) {
        text.Text t = *line, edited = get<text.Text>(edit.edited);
        text.textClear(t);
        if (edit.done != 0) text.textAdd(t, "Done: "); else text.textAdd(t, "Typing: ");
        for (uint i = 0; i < edited.count; i++) text.textAddChar(t, text.textGetChar(edited, i));
        *line = t;
    }
    if (number.changed.id != ENTITY_NONE.id) {
        text.Text t = *line;
        text.textClear(t);
        if (number.done != 0) text.textAdd(t, "Number: "); else text.textAdd(t, "Dragging: ");
        text.textAddFixed(t, get<numbers.Number>(number.changed).value, 2);
        *line = t;
    }
}
