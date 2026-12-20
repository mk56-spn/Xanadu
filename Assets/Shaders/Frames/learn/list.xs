module learn.list;
use ui.ui2d as ui;
use ui.theme;
use engine.text as text;

// A list longer than its window: the wheel and the bar scroll it, and a press picks a row. Beside it, a strip that scrolls across.

singleton Window : ui.Row { ui.Box(float2(720.0, 400.0), 12.0); ui.Stack(ui.Across, 12.0); ui.Style(ThemeSurface, ThemeText, 8.0); ui.Place(float2(600.0, 320.0)); }
singleton Rows : ui.List { ui.Stack(ui.Down, 2.0); ui.Box(float2(0.0, 0.0), 4.0); ui.Style(ThemeInset, ThemeText, 4.0); }
singleton Side : ui.Column { ui.Stack(ui.Down, 12.0); ui.Grow(1.0); }
singleton Chosen : ui.Label { ui.Box(float2(0.0, 40.0)); text.Text(size: 28.0); }
singleton Strip : ui.Row { ui.Scroll; ui.Stack(ui.Across, 4.0); ui.Box(float2(0.0, 0.0), 4.0); ui.Style(ThemeInset, ThemeText, 4.0); }

component RowIndex { uint index; }
prefab ListRow : ui.Button { RowIndex; text.Text(size: 14.0, align: text.TextLeft); }
prefab Card : ui.Button { ui.Box(float2(96.0, 64.0), 8.0); }

singleton State { uint row; }

void Start() { Build(); }

void Frame()
{
    ui.React();
    Answer();
    PickRow(); UnpickRow();
    SayChosen();
    ui.Layout();
}

void Build(Window window, Rows rows, Side side, Chosen chosen, Strip strip)
{
    cmd.AddChild(window, rows);
    cmd.AddChild(window, side);
    cmd.AddChild(side, chosen);
    cmd.AddChild(side, strip);
    for (uint i = 0u; i < 60u; i++) {
        text.Text t = {};
        t.size = 14.0;
        text.textAdd(t, "Row ");
        text.textUint(t, i);
        Entity row = cmd.Spawn(ListRow, RowIndex(i), t);
        cmd.AddChild(rows, row);
    }
    for (uint i = 0u; i < 8u; i++) {
        text.Text t = {};
        t.size = 14.0;
        t.align = text.TextCentre;
        text.textAdd(t, "Card ");
        text.textUint(t, i);
        Entity card = cmd.Spawn(Card, t);
        cmd.AddChild(strip, card);
    }
}

void Answer(ui.Pointed at, State s) { if (has<RowIndex>(at.pressed)) s.row = get<RowIndex>(at.pressed).index; }
void PickRow(Entity e, in RowIndex row, !ui.Picked, State s) { if (row.index == s.row) cmd.Add(e, ui.Picked); }
void UnpickRow(Entity e, in RowIndex row, ui.Picked, State s) { if (row.index != s.row) cmd.Remove(e, ui.Picked); }

void SayChosen(ref text.Text t, Chosen, State s)
{
    text.textClear(t);
    text.textAdd(t, "Row ");
    text.textUint(t, s.row);
}
