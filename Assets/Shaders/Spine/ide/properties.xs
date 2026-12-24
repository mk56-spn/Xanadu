module ide.properties;
using engine.text as text;
using ui.ui2d as ui;
using ui.menu as menu;
using ui.field as fields;
using ui.number as numbers;
using ui.slider as slider;
using ui.icons as icons;
using ui.theme;
using ide.components;
using ide.design as design;
using ide.headings as headings;

// The UI section's right side: the selected widget's properties, by section. The host sends the lines (`idePropRows`), as it
// knows what the widget has, and hears what is set as acts of the section's (design.ask). Each line of the panel has a cell
// of every kind and shows those its row needs.

const uint Lines = 80, Lanes = 4, MaxOptions = 72;

/// Kinds of row: a section's heading, up to four numbers, a switch, a choice from a list, one shown as buttons side by side, and a line of text.
const uint Section = 0, Numbers = 1, Toggle = 2, Choice = 3, Segments = 4, Words = 5;
/// What a choice's options have beside their names, each its own place in the list: a colour of the theme, an icon.
const uint Swatches = 1, Icons = 2;

/// `value` has the numbers; or the chosen option (-1 for none of them), 1 for a switch that is on, or which of idePropTexts.
/// `count` is how many numbers, or a section's own number. `first` and `options` are its part of idePropOptions. `detail` is
/// the digits after the point, or a list's columns, and from bit 16 Swatches or Icons.
struct PropRow { uint4 label[2]; float4 value; uint kind; uint count; uint first; uint options; float step; float minimum; float maximum; uint detail; };

inbox PropRow idePropRows[80];
/// (a number that changes with what the rows are, how many, 0, 0).
inbox uint4 idePropAt[1];
/// The names of every list's options, sixteen characters each.
inbox uint4 idePropOptions[256];
/// The widget's name and its words, 64 characters each.
inbox uint4 idePropTexts[8];

/// Which row a cell shows, which of the row's cells of its kind it is, the number the rows had, and the frames it keeps what
/// was set in it, until the host has heard.
component Cell { uint row; uint part; uint number; uint wait; }
const uint Patience = 12;

public singleton PropertiesPanel : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 0, ui.Stretch); }
singleton Empty : ui.Label { ui.Box(float2(0, 48), 12); ui.Style(ThemeNone, ThemeTextDim, 0); text.makeText("Select a widget in the tree or on the canvas", 14); }
singleton LineList : ui.List { ui.Stack(ui.Vertical, 2, ui.Stretch); }

prefab Line : ui.Row { Cell; ui.Hidden; ui.Box(float2(0, 28), half2(10, 0)); ui.Stack(ui.Horizontal, 4, 0.5); }
prefab HeadingCell : ui.Button { Cell; ui.Grow(1); ui.Box(float2(0, 28), half2(20, 0)); ui.Style(ThemeClear, ThemeTextBright, 0); ui.Border(ThemeHairline, ui.Bottom); text.Text(size: 14, face: text.SansSemibold); }
prefab LabelCell : ui.Label { Cell; ui.ClipText; ui.Box(float2(112, 24), 4); ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 13); }
prefab NumberCell : numbers.NumberField { Cell; ui.Hidden; ui.Grow(1); ui.Box(float2(40, 24), half2(8, 0)); text.Text(size: 13); }
prefab SegmentCell : ui.Button { Cell; ui.Hidden; ui.Grow(1); ui.Box(float2(0, 24), half2(2, 0)); text.Text(size: 13, align: text.TextCentre); }
prefab SwitchCell : slider.SwitchBox { Cell; ui.Hidden; }
prefab ChoiceCell : ui.Button { Cell; ui.Hidden; ui.Grow(1); ui.Box(float2(0, 24), half2(8, 0)); text.Text(size: 13); }
prefab TextCell : fields.TextField { Cell; ui.Hidden; ui.Grow(1); ui.Box(float2(40, 24), half2(8, 0)); text.Text(size: 13); }

/// The list a choice opens, shared by them all; its items show the options of the row it is open for.
singleton Choices : menu.ContextMenu { OwnMenu; ui.Stack(ui.Vertical, 0, ui.Stretch); }
prefab OptionItem : menu.Item { Cell; ui.Hidden; ui.Box(float2(0, 26), half2(26, 0)); }

/// A colour of the game's theme, or an icon, at the left of a choice or an option.
prefab SwatchMark : ui.Widget { ui.Hidden; ui.Position(float2(6, 0), float2(0, 0.5)); ui.Box(float2(14, 14)); ui.Style(ThemeNone, ThemeText, 3); ui.Border(ThemeEdge); }
prefab IconMark : icons.IconView { ui.Hidden; ui.Position(float2(5, 0), float2(0, 0.5)); icons.Icon(icons.Shape.Star, 16, ThemeText); }

singleton Props {
    uint folded;        // a bit for each section that is folded, by its number
    PropRow open;       // the row the list is open for
    uint openRow;
    uint openNumber;
}

void Start() { Build(); }

void Build()
{
    Entity head = cmd.SpawnChild(PropertiesPanel, headings.PanelHead);
    headings.addTitle(head, "Properties");
    cmd.AddChild(PropertiesPanel, Empty);
    cmd.AddChild(PropertiesPanel, LineList);
    for (uint r = 0; r < Lines; r++) {
        Entity line = cmd.SpawnChild(LineList, Line, Cell(r));
        Entity heading = cmd.SpawnChild(line, HeadingCell, Cell(r));
        cmd.SpawnChild(heading, icons.IconView, icons.Icon(icons.Shape.ChevronDown, 14, ThemeTextDim), ui.Position(float2(0, 0), float2(0, 0.5)));
        cmd.SpawnChild(line, LabelCell, Cell(r));
        for (uint n = 0; n < Lanes; n++) cmd.SpawnChild(line, NumberCell, Cell(r, n));
        for (uint s = 0; s < Lanes; s++) cmd.SpawnChild(line, SegmentCell, Cell(r, s));
        cmd.SpawnChild(line, SwitchCell, Cell(r));
        Entity choice = cmd.SpawnChild(line, ChoiceCell, Cell(r));
        cmd.SpawnChild(choice, SwatchMark);
        cmd.SpawnChild(choice, IconMark);
        cmd.SpawnChild(line, TextCell, Cell(r));
    }
    for (uint i = 0; i < MaxOptions; i++) {
        Entity item = cmd.SpawnChild(Choices, OptionItem, menu.MenuItem(i + 1), Cell(i), text.Text(size: 13));
        cmd.SpawnChild(item, SwatchMark);
        cmd.SpawnChild(item, IconMark);
    }
}

uint rowCount() { return idePropAt.count == 0 ? 0 : min(min(idePropAt[0].y, idePropRows.count), Lines); }
uint rowsNumber() { return idePropAt.count == 0 ? 0 : idePropAt[0].x; }

/// What is set in the panel goes to the host. Call it after design.HandleInput, menu, fields, numbers and slider.HandleInput.
public void HandleInput() { HearClicks(); HearChoice(); HearNumbers(); HearWords(); }

void setProperty(Cell c, uint part, float value, uint done = 1) { design.ask(design.SetProp, design.NoRow, c.row | part << 16, c.number, float2(value, float(done))); }

void HearClicks()
{
    Entity e = ui.PointerState.clicked;
    if (!has<Cell>(e) || (ui.PointerState.buttons & 1) == 0) return;
    Cell c = get<Cell>(e);
    if (has<OptionItem>(e) || c.row >= rowCount()) return;
    PropRow row = idePropRows[c.row];
    if (has<HeadingCell>(e)) Props.folded ^= 1u << (row.count & 31);
    else if (has<SegmentCell>(e)) setProperty(c, 0, float(c.part));
    else if (has<SwitchCell>(e)) {
        setProperty(c, 0, get<slider.Switch>(e).on ? 1 : 0);
        at<Cell>(e)->wait = Patience;
    } else if (has<ChoiceCell>(e)) {
        Props.open = row;
        Props.openRow = c.row;
        Props.openNumber = c.number;
        float4 rect = get<ui.Box>(e).rect;
        menu.openContextMenu(Choices, e, rect.xy + float2(0, rect.w + 2));
    }
}

void HearChoice()
{
    if (menu.MenuState.value == 0 || menu.MenuState.menu != Choices) return;
    setProperty(Cell(Props.openRow, 0, Props.openNumber, 0), 0, float(menu.MenuState.value - 1));
}

void HearNumbers(numbers.Changed changed)
{
    if (!has<NumberCell>(changed.field)) return;
    Cell* c = at<Cell>(changed.field);
    c->wait = Patience;
    setProperty(*c, c->part, get<numbers.Number>(changed.field).value, changed.done);
}

void HearWords(fields.Edited edited)
{
    if (!has<TextCell>(edited.field)) return;
    Cell* c = at<Cell>(edited.field);
    c->wait = Patience;
    design.askText(c->row, c->number, edited.done, at<text.Text>(edited.field));
}

/// Shows the rows the host sent. Call it before numbers.Layout and ui.Layout.
public void Update()
{
    UpdateEmpty(); UpdateLines(); UpdateHeadings(); UpdateLabels(); UpdateNumbers(); UpdateSegments(); UpdateSwitches(); UpdateChoices();
    UpdateWords(); UpdateList(); UpdateOptions();
}

void hide(Entity e, bool hidden) { if (has<ui.Hidden>(e) != hidden) cmd.Set(e, ui.Hidden, hidden); }

/// Whether a cell has the pointer or the keys, or was just set: its row's value would take away what is being done.
bool busy(Entity e, inout Cell c)
{
    if (ui.Focus.widget == e || fields.FieldState.field == e || numbers.NumberState.dragged == e) return true;
    if (c.wait != 0 && c.number == rowsNumber()) { c.wait--; return true; }
    c.wait = 0;
    return false;
}

/// The row a cell shows, if it is one of `kind`; the cell is hidden otherwise.
bool showsRow(Entity e, Cell c, uint kind, out PropRow row)
{
    row = (PropRow)0;
    bool shows = c.row < rowCount();
    if (shows) { row = idePropRows[c.row]; shows = row.kind == kind; }
    hide(e, !shows);
    return shows;
}

void UpdateEmpty() { hide(Empty, rowCount() != 0); }

void UpdateLines(Entity e, in Cell c, Line)
{
    bool hidden = c.row >= rowCount();
    if (!hidden && idePropRows[c.row].kind != Section)
        for (int i = int(c.row) - 1; i >= 0; i--)
            if (idePropRows[i].kind == Section) { hidden = (Props.folded >> (idePropRows[i].count & 31) & 1) != 0; break; }
    hide(e, hidden);
}

void setLabel(inout text.Text t, PropRow row) { text.textClear(t); for (uint i = 0; i < 2; i++) text.textAddPacked(t, row.label[i]); }

void UpdateHeadings(Entity e, in Cell c, ref text.Text t, HeadingCell)
{
    PropRow row;
    if (!showsRow(e, c, Section, row)) return;
    setLabel(t, row);
    at<icons.Icon>(childAt(e, 0))->shape = (Props.folded >> (row.count & 31) & 1) != 0 ? icons.Shape.ChevronRight : icons.Shape.ChevronDown;
}

void UpdateLabels(Entity e, in Cell c, ref text.Text t, LabelCell)
{
    bool shows = c.row < rowCount() && idePropRows[c.row].kind != Section;
    hide(e, !shows);
    if (shows) setLabel(t, idePropRows[c.row]);
}

void UpdateNumbers(Entity e, ref Cell c, ref numbers.Number n, NumberCell)
{
    if (busy(e, c)) return;
    bool shows = c.row < rowCount() && idePropRows[c.row].kind == Numbers && c.part < idePropRows[c.row].count;
    hide(e, !shows);
    c.number = rowsNumber();
    if (!shows) return;
    PropRow row = idePropRows[c.row];
    n.value = row.value[c.part];
    n.step = row.step;
    n.minimum = row.minimum;
    n.maximum = row.maximum;
    n.decimals = row.detail & 0xFFFF;
}

void UpdateSegments(Entity e, ref Cell c, ref text.Text t, SegmentCell)
{
    bool shows = c.row < rowCount() && idePropRows[c.row].kind == Segments && c.part < idePropRows[c.row].options;
    hide(e, !shows);
    c.number = rowsNumber();
    if (!shows) return;
    PropRow row = idePropRows[c.row];
    text.textClear(t);
    text.textAddPacked(t, idePropOptions[row.first + c.part]);
    bool lit = int(row.value.x) == int(c.part);
    if (has<ui.Selected>(e) != lit) cmd.Set(e, ui.Selected, lit);
}

void UpdateSwitches(Entity e, ref Cell c, ref slider.Switch s, SwitchCell)
{
    PropRow row;
    if (!showsRow(e, c, Toggle, row) || busy(e, c)) return;
    c.number = rowsNumber();
    s.on = row.value.x != 0;
}

void UpdateChoices(Entity e, ref Cell c, ref text.Text t, ref ui.Box b, ChoiceCell)
{
    PropRow row;
    c.number = rowsNumber();
    if (!showsRow(e, c, Choice, row)) return;
    text.textClear(t);
    int chosen = int(row.value.x);
    if (chosen < 0) text.textAdd(t, "Custom");
    else text.textAddPacked(t, idePropOptions[row.first + chosen]);
    uint marks = row.detail >> 16;
    b.padding = half2(marks != 0 ? 28 : 8, 0);
    mark(e, marks, chosen);
}

void UpdateWords(Entity e, ref Cell c, ref text.Text t, TextCell)
{
    if (busy(e, c)) return;
    PropRow row;
    c.number = rowsNumber();
    if (!showsRow(e, c, Words, row)) return;
    text.textClear(t);
    for (uint i = 0; i < 4; i++) text.textAddPacked(t, idePropTexts[4 * uint(row.value.x) + i]);
}

void UpdateList() { Choices.Stack.columns = max(Props.open.detail & 0xFFFF, 1); }

void UpdateOptions(Entity e, in Cell c, ref text.Text t, OptionItem)
{
    bool shows = c.row < Props.open.options;
    hide(e, !shows);
    if (!shows) return;
    text.textClear(t);
    text.textAddPacked(t, idePropOptions[Props.open.first + c.row]);
    uint marks = Props.open.detail >> 16;
    bool chosen = marks == 0 && int(Props.open.value.x) == int(c.row);
    if (has<menu.Checked>(e) != chosen) cmd.Set(e, menu.Checked, chosen);
    mark(e, marks, int(c.row));
}

/// Shows option `option`'s mark, of the two children `e` has for one.
void mark(Entity e, uint marks, int option)
{
    Entity swatch = childAt(e, 0), icon = childAt(e, 1);
    hide(swatch, marks != Swatches || option < 0 || option >= int(ThemeColours));
    hide(icon, marks != Icons || option < 0);
    if (marks == Swatches && option >= 0 && option < int(ThemeColours)) at<ui.Box>(swatch)->background = half4(DefaultColours[option]);
    if (marks == Icons && option >= 0) at<icons.Icon>(icon)->shape = (icons.Shape)option;
}
