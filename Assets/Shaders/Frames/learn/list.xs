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

void Start() { BuildWindow(); }

void Frame()
{
    ui.HandleInput();
    HandleClicks();
    SelectRow(); DeselectRow();
    UpdateSelectedLabel();
    ui.Layout();
}

void BuildWindow(Window window, Rows rows, Side side, SelectedLabel selectedLabel, CardStrip cardStrip)
{
    cmd.AddChild(window, rows);
    cmd.AddChild(window, side);
    cmd.AddChild(side, selectedLabel);
    cmd.AddChild(side, cardStrip);
    for (uint i = 0; i < 60; i++) {
        text.Text t = {};
        t.size = 14;
        text.textAdd(t, "Row ");
        text.textAdd(t, i);
        Entity row = cmd.Spawn(ListRow, RowIndex(i), t);
        cmd.AddChild(rows, row);
    }
    for (uint i = 0; i < 8; i++) {
        text.Text t = {};
        t.size = 14;
        t.align = text.TextCentre;
        text.textAdd(t, "Card ");
        text.textAdd(t, i);
        Entity card = cmd.Spawn(Card, t);
        cmd.AddChild(cardStrip, card);
    }
}

void HandleClicks(ui.PointerState pointer, State s) { if (has<RowIndex>(pointer.clicked)) s.row = get<RowIndex>(pointer.clicked).index; }
void SelectRow(Entity e, in RowIndex row, !ui.Selected, State s) { if (row.index == s.row) cmd.Add(e, ui.Selected); }
void DeselectRow(Entity e, in RowIndex row, ui.Selected, State s) { if (row.index != s.row) cmd.Remove(e, ui.Selected); }

void UpdateSelectedLabel(ref text.Text t, SelectedLabel, State s)
{
    text.textClear(t);
    text.textAdd(t, "Row ");
    text.textAdd(t, s.row);
}
