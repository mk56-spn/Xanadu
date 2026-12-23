module mockups.empress;
using engine.text;
using ui.ui2d as ui;
using ui.icons as icons;
using ui.theme;
using mockups.kit as kit;
using mockups.arcade as arcade;
using mockups.content as content;
using mockups.source as source;
using mockups.tracks as tracks;
using mockups.game as game;

// 7 Empress: Stage after beatmania IIDX 16 EMPRESS. The game is the picture in the middle, the source is the list of songs at
// the right with the caret's line as its bright bar, and the recording is played on a turntable and seven keys. A butterfly
// sits on whatever is selected. The pink, the silver and the sparks stay on the frame; the source has a plain dark ground.

const float SideWidth = 288, CodeWidth = 672, DeckHeight = 212;
const float Out = 20;                                     // how far a selected line's bar runs out of its panel
const float Body = 14, Small = 13;
const float LineHeight = 21;

singleton EmpressParts { Entity over; Entity left; Entity main; Entity side; }

public void SetColours()
{
    static const uint theme[22] = {
        0x12080E, 0x05070D, 0x34202B, 0x432A38, 0x56364A, 0x5E1140, 0xFFF4FA, 0xEFE3EA, 0xBFA9B6, 0xFFFFFF, 0xF23D9B,
        0xD9D3DE, 0x5CC8F5, 0xFFB53D, 0xFF4257, 0x05070D, 0x05070D, 0xFFFFFF, 0x1D1018, 0xE3A15C, 0xFFFFFF, 0x7A1450
    };
    static const uint syntax[7] = { 0xEFE3EA, 0xFF8CC3, 0x8AD4F2, 0xFFFFFF, 0xFFB86B, 0x9A8792, 0xB7A3AF };
    static const uint rows[6] = { 0xF4EEF3, 0xB79AAB, 0xF4EEF3, 0xF23D9B, 0xFFB53D, 0x5CC8F5 };
    kit.setTheme(theme);
    kit.setSyntax(syntax);
    kit.setTracks(rows, ThemeBad);
    Theme.colours[ThemeSurface].a = 0.92;
    Theme.colours[ThemeInset].a = 0.55;
    Theme.colours[ThemeHairline].a = 0.10;
}

public void Build() { BuildStage(); BuildMark(); BuildTop(); BuildFiles(); BuildInspector(); BuildDeck(); BuildCode(); }

// ── The frame ──

/// The metal and lacquer round the picture: the band along the top, a list's panel, and the deck at the bottom.
component Chrome { uint part; }
const uint Band = 0, ListLeft = 1, ListRight = 2, Deck = 3;
prefab ChromeColumn : ui.Column { ui.CustomDraw; Chrome; }

/// Pink lacquer: a gradient with scan lines and sparks.
float4 lacquer(float2 p, float height)
{
    float t = saturate(p.y / height);
    float3 c = lerp(float3(0.82, 0.24, 0.54), float3(0.36, 0.03, 0.19), smoothstep(0, 1, t));
    c *= frac(p.y / 4) < 0.5 ? 1 : 0.93;
    // A wide ribbon that crosses the band.
    float ribbon = abs(p.y - 0.5 * height - 24 * sin(p.x / 190)) - 9 * (1 + sin(p.x / 310));
    c += float3(0.13, 0.08, 0.10) * saturate(0.5 - ribbon);
    return float4(saturate(c), 1);
}

/// Silver, at `d` pixels inside an edge: a dark line, a bright bevel, then a dark line.
float4 silver(float4 under, float d, float along)
{
    float shine = 0.5 + 0.5 * sin(along / 70);
    float3 metal = lerp(float3(0.60, 0.55, 0.62), float3(1, 0.98, 1), shine);
    under = arcade.put(under, float4(0.10, 0.02, 0.06, 1), saturate(d + 0.5) * saturate(6 - d));
    return arcade.put(under, float4(metal, 1), saturate(d - 0.5) * saturate(4 - d));
}

/// Where the band's lower edge is: deep at the sides, shallow over the picture.
float bandEdge(float x) { return 56 + 28 * saturate((430 - x) / 28) + 28 * saturate((x - 1240) / 28); }

/// The deck, `d` pixels below its edge.
float4 deckColour(float d, float x)
{
    float4 c = arcade.put(float4(0, 0, 0, 0), Theme.colours[ThemeSurface], saturate(d + 0.5));
    c = arcade.put(c, lacquer(float2(x, max(d, 0) * 3), 60), saturate(d + 0.5) * saturate(12.5 - d));
    c = silver(c, d, x);
    return silver(c, 14 - d, x + 90);
}

colour ChromeLook(in Chrome part, in ui.Box b, ChromeColumn, Pixel px)
{
    float2 size = b.rect.zw, p = px.local + 0.5 * size;
    float4 c = float4(0, 0, 0, 0), glass = Theme.colours[ThemeSurface];
    if (part.part == Band) {
        float d = bandEdge(p.x) - p.y;
        d *= (p.x > 402 && p.x < 430) || (p.x > 1240 && p.x < 1268) ? 0.707 : 1;
        c = arcade.put(float4(0, 0, 0, 0.35 * saturate(1 + d / 12)), lacquer(p, 88), saturate(d + 0.5));
        float light = arcade.sparks(p + 7, 46, 0.42) * (0.65 + 0.35 * sin(2 * time + p.x * 0.013)) * (p.x < 420 || p.x > 1240 ? 1 : 0.35);
        c.rgb += light * saturate(d - 5);
        return silver(c, d, p.x + 2 * p.y);
    }
    if (part.part == Deck) {
        // The deck's edge rises over the controls and falls away beside them.
        float edge = 22 * saturate((p.x - 420) / 22), d = p.y - edge;
        d *= p.x > 420 && p.x < 442 ? 0.707 : 1;
        return deckColour(d, p.x);
    }
    // A list: black glass from its edge, and a silver rail there. The strip outside it is for the selected line.
    // Beside the deck, the strip carries the deck on to the rail.
    if (part.part == ListRight && p.x < Out) c = deckColour(p.y - (size.y - DeckHeight + 22), p.x + 1228);
    float d = part.part == ListRight ? p.x - Out : size.x - Out - p.x;
    c = arcade.put(c, glass, saturate(d + 0.5));
    return silver(c, d, p.y);
}

/// The bright bar of a list's selected line, with a pointed bracket at the end that runs out.
component Bar { uint right; }
prefab BarBox : ui.Widget { ui.CustomDraw; Bar; }
colour BarLook(in Bar bar, in ui.Box b, BarBox, Pixel px)
{
    float2 size = b.rect.zw, p = px.local + 0.5 * size;
    if (bar.right != 0) p.x = size.x - p.x;               // x from the end that runs out
    float middle = abs(p.y - 0.5 * size.y), d = min(0.5 * size.y - middle, (p.x - 0.45 * middle) * 0.91);
    float t = saturate((p.x - 14) / (0.75 * size.x));
    float3 fill = lerp(float3(0.90, 0.13, 0.55), float3(0.30, 0.04, 0.18), sqrt(t));
    fill += (p.y < 0.5 * size.y ? 0.07 : 0) * (1 - t);
    float4 c = arcade.put(float4(0, 0, 0, 0), float4(fill, 1), saturate(d + 0.5));
    c = arcade.put(c, float4(1, 0.78, 0.90, 1), saturate(d + 0.5) * saturate(2 - d) * (1 - 0.65 * t));
    // The bracket: a silver chevron along the point.
    float inner = (p.x - 0.45 * middle) * 0.91;
    return arcade.put(c, float4(1, 0.97, 1, 1), saturate(inner - 3) * saturate(7 - inner) * saturate(d + 0.5));
}

void BuildStage()
{
    Entity page = cmd.Spawn(ui.Widget, ui.Grow(1), ui.Box(float2(0, 0)), ui.Style(ThemeBackdrop, ThemeText, 0));
    game.addGame(page, float2(0, 0), 0, float2(-196, -40));
    EmpressParts.over = kit.column(page, float2(0, 0), float2(0, 0), 0);
}

// ── The band ──

void addMode(Entity parent, Characters name, bool selected)
{
    Entity mode = arcade.slabRow(parent, float2(0, 32), float2(18, 0), 0, selected ? ThemePrimary : ThemeNone, 12);
    kit.words(mode, name, 15, selected ? ThemeSelected : ThemeTextBright, selected ? SansBold : SansSemibold);
}

void BuildTop()
{
    Entity band = cmd.SpawnChild(EmpressParts.over, ChromeColumn, Chrome(Band), ui.Stack(ui.Vertical, 0, ui.Stretch), ui.Box(float2(0, 96)));
    Entity top = kit.row(band, float2(0, 84), float2(24, 0), 0, ThemeNone, 0, 0);
    Entity left = kit.row(top, float2(0, 80), float2(0, 0), 0);
    kit.grow(left);
    arcade.lettering(left, "Traversal", 50, float2(268, 76), arcade.Jewel, 0.0, 0.8, 1.6, 2.8, 0.05);
    Entity wing = arcade.addButterfly(left, 52, ThemePrimary, 0.35);
    kit.place(wing, 246, 6);

    Entity modes = kit.row(top, float2(0, 52), float2(0, 0), 2);
    addMode(modes, "Write", true);
    addMode(modes, "Play", false);
    addMode(modes, "Graph", false);
    addMode(modes, "Measure", false);
    addMode(modes, "Learn", false);

    Entity right = kit.row(top, float2(0, 80), float2(0, 0), 16, ThemeNone, 0, 0.5, 1);
    kit.grow(right);
    kit.words(right, "Search", 15, ThemeTextBright, SansSemibold);
    kit.gap(right, 8, 0);
    kit.words(right, "Revert", 15, ThemeTextBright, SansSemibold);
    kit.gap(right, 8, 0);
    Entity save = arcade.slabRow(right, float2(0, 36), float2(28, 0), 0, ThemePrimary, 12);
    kit.words(save, "Save", 15, ThemeSelected, SansBold);

    Entity main = kit.row(EmpressParts.over, float2(0, 0), float2(0, 0), 0, ThemeNone, 0, ui.Stretch);
    kit.grow(main);
    EmpressParts.main = main;
    EmpressParts.left = kit.column(main, float2(0, 0), float2(0, 0), 0);
    kit.grow(EmpressParts.left);
    Entity upper = kit.row(EmpressParts.left, float2(0, 0), float2(0, 0), 0, ThemeNone, 0, 0);
    kit.grow(upper);
    EmpressParts.side = kit.column(upper, float2(SideWidth + Out, 0), float2(0, 0), 14);
}

// ── The left side ──

void addTitle(Entity parent, Characters name, Characters end)
{
    Entity head = kit.row(parent, float2(0, 34), float2(0, 0), 8);
    kit.words(head, name, Body, ThemeTextBright, SansBold);
    kit.space(head);
    kit.words(head, end, Small, ThemeTextDim);
    kit.gap(head, 12, 0);
}

/// The files as the list of songs: how many lines each has stands where the level does.
void BuildFiles()
{
    Entity files = cmd.SpawnChild(EmpressParts.side, ChromeColumn, Chrome(ListLeft), ui.Stack(ui.Vertical, 0, ui.Stretch), ui.Box(float2(0, 0), half2(0, 6)));
    Entity head = kit.row(files, float2(0, 34), float2(24, 0), 20);
    kit.words(head, "Files", Body, ThemeTextBright, SansBold);
    kit.words(head, "World", Body, ThemeTextDim);
    kit.words(head, "Assets", Body, ThemeTextDim);
    for (uint i = 0; i < content.FileCount; i++) {
        bool open = i == content.OpenFile;
        Entity item = kit.row(files, float2(0, 29), float2(0, 0), 0);
        if (open) {
            Entity bar = cmd.SpawnChild(item, BarBox, Bar(1), ui.Box(float2(SideWidth + Out, 29)));
            kit.place(bar, 0, 0);
        }
        cmd.SpawnChild(item, ui.Label, content.numberText(content.fileLines(i), Small, TextRight, open ? SansBold : SansSemibold), ui.Style(ThemeNone, open ? ThemeTextBright : ThemeTextMuted, 0), ui.Box(float2(50, 0)));
        kit.gap(item, 14, 0);
        kit.words(item, content.fileName(i), 15, open ? ThemeTextBright : ThemeText, open ? SansBold : Sans);
    }
}

void BuildInspector()
{
    Entity card = cmd.SpawnChild(EmpressParts.side, ChromeColumn, Chrome(ListLeft), ui.Stack(ui.Vertical, 0, ui.Stretch), ui.Box(float2(0, 0), half2(0, 6)));
    Entity inside = kit.column(card, float2(0, 0), float2(24, 0), 0);
    addTitle(inside, "StreamPath", "#32771");
    for (uint i = 0; i < content.FieldCount; i++) {
        Entity field = kit.row(inside, float2(0, 30), float2(0, 0), 12);
        kit.edge(field, ui.Top);
        kit.wordsIn(field, content.fieldName(i), 52, TextLeft, Small, ThemeTextDim);
        if (i == 3 || i == 5) kit.space(field);
        else {
            float share = i == 0 ? 0.40 : i == 1 ? 0.50 : i == 2 ? 1.0 : 0.18;
            Entity slider = kit.meter(field, share, float2(0, 0), 4, ThemeAccent, ThemeButton, 12);
            kit.grow(slider);
        }
        kit.wordsIn(field, content.fieldValue(i), i == 3 ? 88 : 40, TextRight, Small, ThemeTextBright, SansSemibold);
        kit.gap(field, 8, 0);
    }
}

// ── The source ──

void BuildCode()
{
    Entity code = cmd.SpawnChild(EmpressParts.main, ChromeColumn, Chrome(ListRight), ui.Stack(ui.Vertical, 0, ui.Stretch), ui.Box(float2(CodeWidth + Out, 0)));
    Entity tabs = kit.row(code, float2(0, 44), float2(48, 0), 28);
    Entity open = kit.row(tabs, float2(0, 44), float2(0, 0), 0);
    kit.edge(open, ui.Bottom, ThemeAccent, 3);
    kit.words(open, "streams.xs", 15, ThemeTextBright, SansBold);
    kit.words(tabs, "route.xs", 15, ThemeTextDim);
    kit.words(tabs, "frame.xs", 15, ThemeTextDim);
    kit.space(tabs);
    icons.addIcon(tabs, icons.Shape::Columns, 16, ThemeTextDim);

    Entity lines = kit.column(code, float2(0, 0), float2(0, 8), 0);
    kit.grow(lines);
    Entity bar = cmd.SpawnChild(lines, BarBox, Bar(0), ui.Box(float2(CodeWidth + Out, 23)));
    kit.place(bar, 0, 8 + (33 - 7) * LineHeight - 1);
    source.codeLines(lines, 7, 46, Body, LineHeight, 68, 33, ThemeNone);

    Entity foot = kit.row(code, float2(0, 60), float2(48, 0), 10);
    kit.edge(foot, ui.Top);
    arcade.gem(foot, 0xE8203C, "0", float2(40, 34), 16, true);
    kit.words(foot, "errors", Small, ThemeTextDim);
    kit.gap(foot, 6, 0);
    arcade.gem(foot, 0xF29A0C, "2", float2(40, 34), 16);
    kit.words(foot, "warnings", Small, ThemeText);
    kit.gap(foot, 6, 0);
    arcade.gem(foot, 0x1B8FE0, "11", float2(40, 34), 16);
    kit.words(foot, "calls a frame", Small, ThemeText);
    kit.space(foot);
    kit.words(foot, "Compiled in 0.4 s", Small, ThemeTextDim);
}

// ── The deck ──

void BuildDeck()
{
    Entity deck = cmd.SpawnChild(EmpressParts.left, ChromeColumn, Chrome(Deck), ui.Stack(ui.Vertical, 0, ui.Stretch), ui.Box(float2(0, DeckHeight)));
    Entity both = kit.row(deck, float2(0, DeckHeight), float2(24, 0), 28, ThemeNone, 0, 0);
    Entity controls = kit.row(both, float2(376, DeckHeight), float2(0, 0), 20, ThemeNone, 0, 0);

    Entity wheel = kit.column(controls, float2(144, 0), float2(0, 0), 0);
    kit.gap(wheel, 0, 28);
    arcade.turntable(wheel, tracks.Now / tracks.Seconds, true, float2(144, 144), 71);
    Entity hand = kit.column(controls, float2(212, 0), float2(0, 0), 8);
    kit.gap(hand, 0, 20);
    arcade.keys(hand, 3, ThemeAccent);
    Entity when = kit.row(hand, float2(0, 24), float2(0, 0), 8);
    arcade.number(when, 458, 3, 2, float2(60, 22), ThemeTextBright, 0.14);
    kit.words(when, "seconds", Small, ThemeTextDim);
    kit.space(when);
    kit.words(when, "frame 1,099", Small, ThemeTextDim);
    Entity budget = kit.row(hand, float2(0, 24), float2(0, 0), 8);
    arcade.number(budget, 62, 3, 0, float2(48, 20), ThemeGood, 0.16);
    kit.words(budget, "%", Small, ThemeGood, SansBold);
    Entity bar = arcade.gauge(budget, 0.621, 0.2, float2(0, 18), ThemeGood, ThemeBad, 5);
    kit.grow(bar);

    Entity rows = kit.column(both, float2(0, 0), float2(0, 0), 0);
    kit.grow(rows);
    kit.gap(rows, 0, 38);
    Entity head = kit.row(rows, float2(0, 22), float2(0, 0), 0);
    kit.gap(head, 84, 0);
    Entity ruler = kit.column(head, float2(0, 22), float2(0, 0), 0);
    kit.grow(ruler);
    tracks.addRuler(ruler, 22, 12, ThemeTextDim);
    for (uint i = 0; i < content.TrackCount; i++) {
        float height = i == 3 ? 36 : 20;
        Entity line = kit.row(rows, float2(0, height), float2(0, 0), 0);
        kit.wordsIn(line, content.trackName(i), 84, TextLeft, Small, ThemeTextDim);
        Entity marks = tracks.addTrack(line, i, height, 4, 1);
        kit.grow(marks);
    }
}

// ── What is selected ──

/// Four silver corners round the selected entity.
tag Corners;
prefab CornerBox : ui.Widget { ui.CustomDraw; Corners; }
colour CornerLook(in ui.Box b, CornerBox, Pixel px)
{
    float2 q = 0.5 * b.rect.zw - abs(px.local);
    float d = min(min(q.x, q.y), (q.x + q.y - 14) * 0.707);
    float4 c = float4(0, 0, 0, 0);
    if (max(q.x, q.y) > 26) return c;
    c = arcade.put(c, float4(0.10, 0.02, 0.06, 1), saturate(d + 0.5) * saturate(5 - d));
    return arcade.put(c, float4(1, 0.62, 0.84, 1), saturate(d - 0.5) * saturate(4 - d));
}

void BuildMark()
{
    float2 at = game.SelectedHead + float2(960 - 196, 540 - 40);
    Entity frame = cmd.SpawnChild(EmpressParts.over, CornerBox, ui.Box(float2(84, 84)));
    kit.place(frame, at.x - 42, at.y - 42);
    Entity tag_ = arcade.slabRow(EmpressParts.over, float2(0, 28), float2(18, 0), 0, ThemeSelected, 10);
    kit.place(tag_, at.x - 42, at.y - 42 - 38);
    kit.words(tag_, "StreamPath", Body, ThemeTextBright, SansBold);
    Entity wing = arcade.addButterfly(EmpressParts.over, 44, ThemeAccent, 0.45);
    kit.place(wing, at.x + 54, at.y - 42 - 66);
}
