module mockups.tricoro;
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

// 6 Tricoro: Folio's page after beatmania IIDX 20 tricoro. White, with black shards at its edges and a turntable for the time.
// Red, yellow and blue are what they are in the game, how hard something is: here, what a call costs. The writing itself is
// left in peace: nothing is drawn behind it and nothing beside it moves.

const float Margin = 64, Gutter = 32;
const float Out = 20;
const float Narrow = 272, Wide = 880, Right = 576;
const float Body = 15, Small = 13;
const float Lean = 10;                                                // how far a slab leans over its height
const uint Red = ThemeBad, Yellow = ThemeWarn, Blue = ThemeAccent;

singleton TricoroParts { Entity page; Entity left; Entity centre; Entity right; }

public void SetColours()
{
    static const uint theme[22] = {
        0xFFFFFF, 0xEEF1F4, 0xE4E8EC, 0xDADFE5, 0xCED5DC, 0xEEF1F4, 0x15171C, 0x23262D, 0x5C636F, 0xFFFFFF, 0x0076D4,
        0x15171C, 0x0A8F55, 0xFFCC00, 0xE30D21, 0xEEF1F4, 0xFFFFFF, 0xD5DAE0, 0xF7F9FA, 0x69707C, 0x101217, 0xEEF1F4
    };
    static const uint syntax[7] = { 0x23262D, 0xC90D20, 0x0065B8, 0x101217, 0x8A6200, 0x6B7380, 0x5C636F };
    static const uint rows[6] = { 0x23262D, 0x8B929D, 0x23262D, 0x0076D4, 0xF2BC00, 0x5C636F };
    kit.setTheme(theme);
    kit.setSyntax(syntax);
    kit.setTracks(rows, Red);
}

public void Build() { BuildPage(); BuildMasthead(); BuildContents(); BuildSource(); BuildFigure(); BuildDetails(); BuildTimeline(); BuildTicker(); }

// ── The page's edges ──

tag Shards;
prefab ShardLayer : ui.Widget { ui.CustomDraw; Shards; }

float cut(float n) { return frac(sin(n * 53.71 + 0.7) * 43758.5453); }

/// Leaning blocks of black, grey and white in thin rows, thickest at the edge `y` counts from.
float4 shards(float4 under, float2 p, float seed, float from, float full, float depth, float tall)
{
    float row = floor(p.y / tall), x = p.x + p.y * 0.9;
    float wide = 46 + 210 * cut(row * 3 + seed), slot = floor(x / wide), pick = cut(slot * 7.3 + row * 1.9 + seed);
    float there = smoothstep(from, full, (slot + 0.5) * wide) * saturate(1.15 - row * tall / depth);
    if (p.y < 0 || p.y >= depth || pick >= there) return under;
    float tone = cut(slot * 2.1 + row * 5.7 + seed);
    float3 c = tone < 0.46 ? float3(0.07, 0.08, 0.10) : tone < 0.74 ? float3(0.80, 0.83, 0.86) : tone < 0.90 ? float3(0.52, 0.56, 0.61) : float3(0.92, 0.94, 0.95);
    return arcade.put(under, float4(c, 1), saturate(min(x - slot * wide, (slot + 1) * wide - x)));
}

colour ShardLook(in ui.Box b, ShardLayer, Pixel px)
{
    float2 p = px.local + 0.5 * b.rect.zw;
    float4 c = float4(0, 0, 0, 0);
    // Large blocks, and thin ones over them.
    c = shards(c, p, 8, 500, 2300, 28, 14);
    c = shards(c, p, 3, 260, 2000, 28, 7);
    float2 q = float2(b.rect.z - p.x, 1044 - p.y);
    c = shards(c, q, 29, 1300, 2400, 28, 14);
    c = shards(c, q, 17, 1250, 2100, 28, 7);
    // The three colours, on the page's left edge.
    if (p.x < 10 && p.y > 30 && p.y < 78) {
        float third = floor((p.y - 30) / 16);
        c = arcade.put(c, third < 1 ? Theme.colours[Red] : third < 2 ? Theme.colours[Yellow] : Theme.colours[Blue], frac((p.y - 30) / 16) < 0.88 ? 1 : 0);
    }
    return c;
}

void BuildPage()
{
    Entity page = kit.page(ui.Vertical, float2(0, 0), 0, ThemeSurface);
    TricoroParts.page = page;
    Entity edges = cmd.SpawnChild(page, ShardLayer, ui.Box(float2(1920, 1080)));
    kit.place(edges, 0, 0);
    Entity rings = arcade.turntable(page, tracks.Now / tracks.Seconds, false, float2(620, 620), 84);
    kit.place(rings, 180 - 310, 928 - 310);
}

// ── The masthead ──

void addSection(Entity nav, Characters name, bool selected)
{
    Entity item = arcade.slabRow(nav, float2(0, 34), float2(selected ? 20 : 12, 0), 8, selected ? ThemePrimary : ThemeNone, Lean);
    if (selected) kit.words(item, "▶", 10, Yellow);
    kit.words(item, name, 16, selected ? ThemeSurface : ThemeTextDim, selected ? SansBold : Sans);
}

void BuildMasthead()
{
    kit.gap(TricoroParts.page, 0, 28);
    Entity top = kit.column(TricoroParts.page, float2(0, 60), float2(Margin, 0), 0);
    Entity mast = kit.row(top, float2(0, 60), float2(0, 0), 0);
    kit.edge(mast, ui.Bottom, ThemeEdge, 2);
    arcade.lettering(mast, "Traversal", 42, float2(Narrow + 22, 58), arcade.Tricolour, 0.22, 0.6, 1.6, 2.2, 0.075);
    addSection(mast, "Source", true);
    kit.gap(mast, 8, 0);
    addSection(mast, "World", false);
    addSection(mast, "Assets", false);
    addSection(mast, "Graph", false);
    addSection(mast, "Performance", false);
    addSection(mast, "Manual", false);
    kit.space(mast);
    kit.words(mast, "Search", 16, ThemeTextDim);
    kit.gap(mast, 32, 0);
    kit.words(mast, "Revert", 16, ThemeTextDim);
    kit.gap(mast, 24, 0);
    Entity save = arcade.slabRow(mast, float2(0, 36), float2(28, 0), 0, ThemePrimary, Lean);
    kit.words(save, "Save", Body, ThemeSurface, SansBold);

    // The left column is wider than its words by Out on both sides, so that the selected line's slab can run past them.
    Entity main = kit.row(TricoroParts.page, float2(0, 0), float2(Margin - Out, 0), 0, ThemeNone, 0, ui.Stretch);
    kit.grow(main);
    TricoroParts.left = kit.column(main, float2(Narrow + 2 * Out, 0), float2(0, 24), 0);
    kit.gap(main, Gutter - Out, 0);
    TricoroParts.centre = kit.column(main, float2(Wide, 0), float2(0, 24), 0);
    kit.gap(main, Gutter, 0);
    TricoroParts.right = kit.column(main, float2(Right, 0), float2(0, 24), 0);
}

// ── The left column ──

void addHeading(Entity parent, Characters name, Characters end, float out = 0)
{
    Entity line = kit.row(parent, float2(0, 28), float2(out, 0), 0, ThemeNone, 0, 0);
    Entity heading = kit.row(line, float2(0, 28), float2(0, 0), 0, ThemeNone, 0, 0);
    kit.grow(heading);
    kit.edge(heading, ui.Bottom, ThemeEdge, 2);
    Entity label = kit.words(heading, name, Small, ThemeTextBright, SansBold);
    kit.grow(label);
    kit.words(heading, end, Small, ThemeTextMuted);
}

/// A line of the left column: the selected one is a black slab that runs out past the column.
void addEntry(Entity parent, Characters name, Text end, bool selected)
{
    Entity item = arcade.slabRow(parent, float2(0, 27), float2(Out, 0), 0, selected ? ThemePrimary : ThemeNone, Lean, selected ? 5 : 0, Yellow);
    Entity label = kit.words(item, name, Body, selected ? ThemeSurface : ThemeText, selected ? SansBold : Sans);
    kit.grow(label);
    cmd.SpawnChild(item, ui.Label, end, ui.Style(ThemeNone, selected ? ThemeSurface : ThemeTextMuted, 0));
}

void addField(Entity parent, Characters name, Characters value)
{
    Entity item = kit.row(parent, float2(0, 28), float2(0, 0), 0);
    kit.edge(item, ui.Bottom);
    Entity label = kit.words(item, name, Body);
    kit.grow(label);
    kit.words(item, value, Body);
}

void BuildContents()
{
    addHeading(TricoroParts.left, "Files", "Lines", Out);
    kit.gap(TricoroParts.left, 0, 4);
    for (uint i = 0; i < content.FileCount; i++)
        addEntry(TricoroParts.left, content.fileName(i), content.numberText(content.fileLines(i), Small, TextRight), i == content.OpenFile);
    kit.gap(TricoroParts.left, 0, 18);
    addHeading(TricoroParts.left, "World", "1,284", Out);
    kit.gap(TricoroParts.left, 0, 4);
    for (uint i = 0; i < content.KindCount; i++)
        addEntry(TricoroParts.left, content.kindName(i), makeText(content.kindTotal(i), Small, TextRight), false);
}

// ── The writing ──

void BuildSource()
{
    Entity head = kit.row(TricoroParts.centre, float2(0, 0), float2(0, 0), 24, ThemeNone, 0, 1);
    Entity title = kit.column(head, float2(0, 0), float2(0, 0), 0);
    kit.grow(title);
    kit.words(title, "streams.xs", 48, ThemeTextBright, SansLight);
    kit.words(title, "51 lines, changed 2 minutes ago. Compiled in 0.4 s.", Body, ThemeTextDim);
    kit.words(head, "Code", Body, ThemeTextBright, SansBold);
    kit.words(head, "Graph", Body, ThemeTextDim);
    kit.words(head, "SPIR-V", Body, ThemeTextDim);
    kit.gap(TricoroParts.centre, 0, 20);

    Entity body = kit.row(TricoroParts.centre, float2(0, 0), float2(0, 0), 0, ThemeNone, 0, 0);
    Entity lines = kit.column(body, float2(640, 0), float2(0, 0), 0);
    source.codeLines(lines, 17, 43, 14, 22, 24, 33, ThemeInset);
    Entity notes = kit.column(body, float2(0, 0), float2(24, 0), 0);
    kit.grow(notes);
    kit.gap(notes, 0, 11 * 22 - 3);
    Entity note = kit.column(notes, float2(0, 0), float2(0, 0), 2);
    Entity flag = kit.row(note, float2(0, 24), float2(0, 0), 0);
    Entity slab = arcade.slabRow(flag, float2(0, 22), float2(14, 0), 0, Yellow, 6);
    kit.words(slab, "Line 29", Small, ThemeTextBright, SansBold);
    kit.words(note, "Character.position is still", 14, ThemeText);
    kit.words(note, "the last frame's: MoveCharacter", 14, ThemeText);
    kit.words(note, "runs after this call.", 14, ThemeText);
}

// ── The game, and what it costs ──

void BuildFigure()
{
    game.addGame(TricoroParts.right, float2(Right, 324), 0);
    Entity caption = kit.row(TricoroParts.right, float2(0, 48), float2(0, 0), 16);
    Entity when = kit.words(caption, "Frame 1,099, at 4.58 seconds", Body, ThemeText);
    kit.grow(when);
    icons.addIcon(caption, icons.Shape::Restart, 18, ThemeText);
    icons.addIcon(caption, icons.Shape::StepBack, 18, ThemeText);
    Entity play = arcade.slabRow(caption, float2(56, 34), float2(20, 0), 0, ThemePrimary, Lean);
    icons.addIcon(play, icons.Shape::Play, 16, ThemeSurface);
    icons.addIcon(caption, icons.Shape::StepForward, 18, ThemeText);
    icons.addIcon(caption, icons.Shape::Expand, 18, ThemeText);

    kit.gap(TricoroParts.right, 0, 10);
    Entity left = kit.row(TricoroParts.right, float2(0, 46), float2(0, 0), 20, ThemeNone, 0, 1);
    Entity amount = kit.row(left, float2(0, 40), float2(0, 0), 6, ThemeNone, 0, 1);
    arcade.number(amount, 62, 3, 0, float2(92, 38), ThemeTextBright, 0.07);
    kit.words(amount, "%", 20, ThemeTextBright, SansBold);
    Entity meters = kit.column(left, float2(0, 40), float2(0, 0), 4);
    kit.grow(meters);
    Entity legend = kit.row(meters, float2(0, 18), float2(0, 0), 0);
    kit.words(legend, "Left of the frame", Small, ThemeTextBright, SansBold);
    kit.space(legend);
    kit.words(legend, "2.59 of 4.17 ms", Small, ThemeTextDim);
    arcade.gauge(meters, 0.621, 0.2, float2(0, 18), Blue, Red, 7, 0.3);
    kit.gap(TricoroParts.right, 0, 18);
}

/// What a call costs beside the others: blue up to 0.10 ms, yellow up to 0.50, then red.
uint costColour(uint hundredths) { return hundredths <= 10 ? Blue : hundredths <= 50 ? Yellow : Red; }

void addCall(Entity parent, Characters name, uint cost, uint colour, bool selected)
{
    Entity item = kit.row(parent, float2(0, 28), float2(0, 0), 12);
    kit.edge(item, ui.Bottom);
    arcade.slabRow(item, float2(18, 13), float2(0, 0), 0, colour, 5);
    Entity label = kit.words(item, name, Body, selected ? ThemeTextBright : ThemeText, selected ? SansBold : Sans);
    kit.grow(label);
    cmd.SpawnChild(item, ui.Label, content.costText(cost, Body, TextRight, selected ? SansBold : Sans), ui.Style(ThemeNone, ThemeText, 0));
}

void BuildDetails()
{
    Entity both = kit.row(TricoroParts.right, float2(0, 0), float2(0, 0), Gutter, ThemeNone, 0, 0);
    Entity left = kit.column(both, float2(0, 0), float2(0, 0), 0), right = kit.column(both, float2(0, 0), float2(0, 0), 0);
    kit.grow(left);
    kit.grow(right);
    addHeading(left, "StreamPath", "#32771");
    for (uint i = 0; i < content.FieldCount; i++) addField(left, content.fieldName(i), content.fieldValue(i));
    addHeading(right, "This frame", "ms");
    addCall(right, "DrawWorld", 74, costColour(74), false);
    addCall(right, "DrawStreams", 31, costColour(31), false);
    addCall(right, "DrawHud", 12, costColour(12), false);
    addCall(right, "MoveNotes", 11, costColour(11), false);
    addCall(right, "HoldStreams", 9, costColour(9), true);
    addCall(right, "Six more", 21, ThemePressed, false);
}

// ── Time ──

void BuildTimeline()
{
    Entity area = kit.row(TricoroParts.page, float2(0, 206), float2(Margin, 0), Gutter, ThemeNone, 0, 0);
    Entity dial = kit.column(area, float2(Narrow, 0), float2(0, 0), 0);
    kit.gap(dial, 0, 1);
    Entity clock = arcade.number(area, 458, 3, 2, float2(74, 30), ThemeTextBright, 0.07);
    kit.place(clock, 180 - 37, 928 - 838 - 20);
    Entity unit = kit.wordsIn(area, "seconds", 80, TextCentre, 12, ThemeTextDim);
    kit.place(unit, 180 - 40, 928 - 838 + 16);

    Entity rows = kit.column(area, float2(0, 0), float2(0, 0), 0);
    kit.grow(rows);
    kit.edge(rows, ui.Top, ThemeEdge, 2);
    kit.gap(rows, 0, 6);
    Entity head = kit.row(rows, float2(0, 24), float2(0, 0), 0);
    kit.wordsIn(head, "Six seconds", 96, TextLeft, Small, ThemeTextBright, SansBold);
    Entity ruler = kit.column(head, float2(0, 24), float2(0, 0), 0);
    kit.grow(ruler);
    tracks.addRuler(ruler, 24, 12, ThemeTextMuted);
    for (uint i = 0; i < content.TrackCount; i++) {
        float height = i == 3 ? 36 : 20;
        Entity line = kit.row(rows, float2(0, height), float2(0, 0), 0);
        kit.wordsIn(line, content.trackName(i), 96, TextLeft, Small, ThemeTextDim);
        Entity marks = tracks.addTrack(line, i, height, 4, 0);
        kit.grow(marks);
    }
}

/// The black strip along the bottom: the last thing the compiler said.
void BuildTicker()
{
    Entity strip = kit.row(TricoroParts.page, float2(0, 36), float2(Margin, 0), 12, ThemePrimary);
    kit.words(strip, "▶", 11, Yellow);
    kit.words(strip, "Compiled streams.xs in 0.4 s, with 2 warnings", 14, ThemeSurface, SansSemibold);
    kit.space(strip);
    kit.words(strip, "Line 34, column 26", Small, ThemePressed);
}
