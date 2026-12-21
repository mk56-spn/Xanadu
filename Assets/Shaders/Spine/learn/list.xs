module learn.list;
using ui.ui2d as ui;
using ui.theme;
using engine.text as text;

// Scrolling example: a vertical list with selectable rows, and a horizontal strip of cards.

singleton Window : ui.Row { ui.Box(float2(720, 400), 12); ui.Stack(ui.Horizontal, 12); ui.Style(ThemeSurface, ThemeText, 8); ui.Position(float2(600, 320)); }
singleton Rows : ui.List { ui.Stack(ui.Vertical, 2); ui.Box(float2(0, 0), 4); ui.Style(ThemeInset, ThemeText, 4); }
singleton Side : ui.Column { ui.Stack(ui.Vertical, 12); ui.Grow(1); }
singleton SelectedLabel : ui.Label { ui.Box(float2(0, 40)); text.Text(size: 28); }
singleton CardStrip : ui.Row { ui.Scroll; ui.Stack(ui.Horizontal, 4); ui.Box(float2(0, 0), 4); ui.Style(ThemeInset, ThemeText, 4); }

component RowIndex { uint index; }
prefab ListRow : ui.Button { RowIndex; text.Text(size: 14, align: text.TextLeft); }
prefab Card : ui.Button { ui.Box(float2(96, 64), 8); }

singleton State { uint row; }

void Start()
{
    cmd.AddChild(Window, Rows);
    cmd.AddChild(Window, Side);
    cmd.AddChild(Side, SelectedLabel);
    cmd.AddChild(Side, CardStrip);
    for (uint i = 0; i < 60; i++) {
        text.Text t = text.makeText("Row ", 14);
        text.textAdd(t, i);
        cmd.SpawnChild(Rows, ListRow, RowIndex(i), t);
    }
    for (uint i = 0; i < 8; i++) {
        text.Text t = ui.buttonText("Card ");
        text.textAdd(t, i);
        cmd.SpawnChild(CardStrip, Card, t);
    }
}

void Frame()
{
    ui.HandleInput();
    PickRow();
    UpdateRowSelection();
    UpdateSelectedLabel();
    ui.Layout();
}

void PickRow(in RowIndex row, ui.Clicked[] clicks) { State.row = row.index; }
void UpdateRowSelection(Entity e, in RowIndex row) { cmd.Set(e, ui.Selected, row.index == State.row); }

void UpdateSelectedLabel(ref text.Text t, SelectedLabel)
{
    text.textClear(t);
    text.textAdd(t, "Row ");
    text.textAdd(t, State.row);
}
