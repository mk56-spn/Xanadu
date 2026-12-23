module ui.lines;
using engine.text as text;
using ui.ui2d as ui;
using ui.theme;

// Virtualised list of text lines: each line has a coloured swatch bar, an optional fixed-width head column, and up to 64
// characters of text. Only RowSlots widgets exist per list, between two spacers sized to the lines above and below, so the
// ui.List scrolls by the wheel and its scroll bar.
//
//     void Start() { Built.out = lines.addLines(Panel, 0, 150); }
//     // fill list 0 with lines.setLine, then lines.setCount(Built.out, count)
//     void Frame() { ui.HandleInput(); lines.HandleInput(); HandleChosen(); lines.Update(); ui.Layout(); }

public const uint MaxLists = 6, MaxLines = 512;
const uint AllLines = 3072;         // MaxLists * MaxLines
const uint RowSlots = 48;

/// Line.flags: the line is selected; the line can be clicked (hover/press highlight and LineChosen event).
public const uint LineLit = 1, LineClicks = 2;

/// A line as the host sends it: head and words (four characters per uint, low byte first, to the first 0), the key its click
/// emits, Line* flags, words colour and swatch colour (RGBA8, red in the low byte; 0 uses theme text / hides swatch).
public struct Line {
    uint4 head[2];
    uint4 words[8];
    uint key;
    uint flags;
    uint colour;
    uint swatch;
};

/// A line list's state.
public component LinesView {
    uint which;             // below MaxLists, each its own
    uint count;             // lines in the list
    float rowHeight = 22;
    float textSize = 13;
    float headWidth;        // 0 hides the head column
    uint first;             // place of the first row slot
    uint visible;           // rows that fit in the viewport
    Entity before;
    Entity after;
}

/// On each row widget: its list, slot index, and the line place currently bound (MaxLines when unused).
component LineRow { uint which; uint slot; uint line; }

/// A clickable line was clicked: the list entity, line place, line key, and pointer buttons.
public event LineChosen { Entity lines; uint line; uint key; uint buttons; }

pool Buffer lines { type: Line, rows: AllLines };

prefab LinesList : ui.List { LinesView; ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Box(float2(0, 0), 4); ui.Style(ThemeClear, ThemeText, 0); }
prefab Spacer : ui.Widget { ui.Box(float2(0, 0)); }
prefab RowWidget : ui.Row {
    LineRow; ui.Hidden; ui.Control; ui.Stack(ui.Horizontal, 6, 0.5); ui.Box(float2(0, 22), 4);
    ui.Style(ThemeClear, ThemeText, 4);
}
prefab Swatch : ui.Widget { ui.Hidden; ui.Box(float2(6, 14)); ui.Style(ThemeNone, ThemeNone, 1); }
prefab HeadLabel : ui.Label { ui.Hidden; ui.ClipText; ui.Box(float2(0, 18)); ui.Style(ThemeNone, ThemeNone, 0); text.Text(size: 13); }
prefab WordsLabel : ui.Label { ui.Grow(1); ui.ClipText; ui.Box(float2(0, 18)); ui.Style(ThemeNone, ThemeNone, 0); text.Text(size: 13); }

/// Creates a line list as a child of `parent`.
public Entity addLines(Entity parent, uint which, float headWidth = 0, float rowHeight = 22, float textSize = 13)
{
    uint w = min(which, MaxLists - 1);
    Entity list = cmd.SpawnChild(parent, LinesList);
    Entity before = cmd.SpawnChild(list, Spacer);
    for (uint s = 0; s < RowSlots; s++) {
        Entity row = cmd.SpawnChild(list, RowWidget, LineRow(which: w, slot: s, line: MaxLines), ui.Box(float2(0, rowHeight), 4));
        cmd.SpawnChild(row, Swatch, ui.Box(float2(6, max(rowHeight - 8, 4))));
        cmd.SpawnChild(row, HeadLabel, ui.Box(float2(max(headWidth, 1), rowHeight - 4)), text.Text(size: textSize));
        cmd.SpawnChild(row, WordsLabel, ui.Box(float2(16, rowHeight - 4)), text.Text(size: textSize));
    }
    Entity after = cmd.SpawnChild(list, Spacer);
    cmd.Add(list, LinesView(which: w, rowHeight: rowHeight, textSize: textSize, headWidth: headWidth, before: before, after: after));
    return list;
}

/// Writes one line into list `which`.
public void setLine(uint which, uint i, Line line)
{
    if (which < MaxLists && i < MaxLines) lines[which * MaxLines + i] = line;
}

/// Sets how many lines `list` holds.
public void setCount(Entity list, uint count)
{
    at<LinesView>(list)->count = min(count, MaxLines);
}

/// Turns clicks on row widgets into LineChosen events. Call it after ui.HandleInput.
public void HandleInput() { EmitChosen(); }

/// Sizes spacers and binds visible row widgets. Call it before ui.Layout.
public void Update() { ComputeView(); BindRows(); }

void EmitChosen(Entity e, in LineRow r, ui.Clicked[] clicks)
{
    if (r.line >= MaxLines) return;
    Line line = lines[r.which * MaxLines + r.line];
    if ((line.flags & LineClicks) != 0) cmd.Emit(LineChosen(parentOf(e), r.line, line.key, clicks[0].buttons));
}

void ComputeView(ref LinesView v, in ui.Box b, in ui.Scroll s)
{
    float inner = max(b.rect.w - 2 * b.padding.y, 0);
    float rowH = max(v.rowHeight, 1);
    uint count = min(v.count, MaxLines);
    uint fits = min(uint(ceil(inner / rowH)) + 1, RowSlots);
    uint first = uint(max(floor(s.offset / rowH), 0));
    if (first >= count) first = 0;
    v.first = first;
    v.visible = fits;
    at<ui.Box>(v.before)->minSize = float2(0, float(first) * rowH);
    uint shown = count > first ? min(count - first, fits) : 0;
    uint below = count > first + shown ? count - first - shown : 0;
    at<ui.Box>(v.after)->minSize = float2(0, float(below) * rowH);
}

void BindRows(Entity row, ref LineRow r)
{
    Entity list = parentOf(row);
    if (!has<LinesView>(list)) return;
    LinesView v = get<LinesView>(list);
    uint place = v.first + r.slot;
    bool shows = r.slot < v.visible && place < min(v.count, MaxLines);
    r.line = shows ? place : MaxLines;
    cmd.Set(row, ui.Hidden, !shows);
    if (!shows) return;
    Line line = lines[r.which * MaxLines + place];
    bool lit = (line.flags & LineLit) != 0;
    bool clicks = (line.flags & LineClicks) != 0;
    cmd.Set(row, ui.Selected, lit);
    cmd.Set(row, ui.Control, clicks);
    at<ui.Style>(row)->background = lit ? ThemeSelected : clicks ? ThemeClear : ThemeNone;
    if (!lit && !clicks) at<ui.Box>(row)->background = half4(0);

    Entity swatch = childAt(row, 0), head = childAt(row, 1), words = childAt(row, 2);
    cmd.Set(swatch, ui.Hidden, line.swatch == 0);
    if (line.swatch != 0) at<ui.Box>(swatch)->background = half4(unpackRgba(line.swatch));

    float4 ink = lit ? Theme.colours[ThemeTextSelected] : line.colour != 0 ? unpackRgba(line.colour) : Theme.colours[ThemeText];
    bool showHead = v.headWidth > 0;
    cmd.Set(head, ui.Hidden, !showHead);
    if (showHead) {
        text.Text* h = at<text.Text>(head);
        text.textClear(*h);
        addPacked(*h, line.head[0]);
        if (h->count == 16) addPacked(*h, line.head[1]);
        h->size = v.textSize;
        h->colour = lit ? ink : Theme.colours[ThemeTextDim];
    }
    text.Text* w = at<text.Text>(words);
    text.textClear(*w);
    for (uint k = 0; k < 4 && w->count == k * 16; k++) addPacked(*w, line.words[k]);
    w->size = v.textSize;
    w->colour = ink;
}

void addPacked(inout text.Text t, uint4 words)
{
    for (uint i = 0; i < 16; i++) {
        uint c = (words[i >> 2] >> ((i & 3) * 8)) & 0xFF;
        if (c == 0) return;
        text.textAddChar(t, c);
    }
}

float4 unpackRgba(uint c)
{
    return float4(float(c & 255), float((c >> 8) & 255), float((c >> 16) & 255), float(c >> 24)) / 255;
}
