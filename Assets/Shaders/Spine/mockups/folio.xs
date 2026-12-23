module mockups.folio;
using engine.text;
using ui.ui2d as ui;
using ui.icons as icons;
using ui.theme;
using mockups.kit as kit;
using mockups.content as content;
using mockups.source as source;
using mockups.tracks as tracks;
using mockups.game as game;

// 3 Folio: the project as a well-set page. Parchment-coloured words on a dark autumn brown, for long days, words in place of
// icons and boxes, and one grid of twelve columns that everything stands on. Problems are notes in the margin, beside the line
// they are about.

const float Margin = 64, Gutter = 32;                                 // the page's sides, and between columns
const float Narrow = 272, Wide = 880, Right = 576;                    // two, six and four of the grid's columns
const float Body = 15, Small = 13;

public singleton FolioParts { Entity page; Entity left; Entity centre; Entity right; }

public void SetColours() { setPalette(); }

/// The colours of Folio, which Frosted folio has too.
public void setPalette()
{
    static const uint theme[22] = {
        0x3B291C, 0x48341F, 0x523D2A, 0x554434, 0x604D3B, 0x48341F, 0xD9BF94, 0xE2D2B6, 0xBCA88A, 0x3B291C, 0xE08A55,
        0x8F7657, 0xA3B06A, 0xE3B04B, 0xEE7A80, 0x48341F, 0x3B291C, 0x5C4732, 0x443020, 0xB3A084, 0xF0E2C8, 0x48341F
    };
    static const uint syntax[7] = { 0xE2D2B6, 0xE08A55, 0xA9B873, 0xF0E2C8, 0xE3B04B, 0xB3A084, 0xBCA88A };
    static const uint rows[6] = { 0xD9BF94, 0xA08A6C, 0xD9BF94, 0x9CAB66, 0xD29A3E, 0xB3A084 };
    kit.setTheme(theme);
    kit.setSyntax(syntax);
    kit.setTracks(rows);
}

/// Folio as it was first: ink on warm white paper.
public void SetWhiteColours() { setWhitePalette(); }
public void setWhitePalette()
{
    static const uint theme[22] = {
        0xF7F4ED, 0xEFEBE1, 0xE6E1D5, 0xDED8CA, 0xD4CDBD, 0xEFEBE1, 0x1D1B17, 0x2B2823, 0x6B655A, 0xF7F4ED, 0xC23B1E,
        0x1D1B17, 0x3E7A4E, 0xC23B1E, 0xC23B1E, 0xEFEBE1, 0xF7F4ED, 0xDAD4C6, 0xFBF9F4, 0x736C5F, 0x14120F, 0xEFEBE1
    };
    static const uint syntax[7] = { 0x2B2823, 0x8E2C17, 0x1F5C6B, 0x14120F, 0x8A5A00, 0x7A7366, 0x6B655A };
    static const uint rows[6] = { 0x2B2823, 0x8B8476, 0x2B2823, 0x1F5C6B, 0xB98A3A, 0x6B655A };
    kit.setTheme(theme);
    kit.setSyntax(syntax);
    kit.setTracks(rows);
}

public void Build() { BuildMasthead(); BuildContents(); BuildSource(); BuildFigure(); BuildDetails(); BuildTimeline(); }

public void addSection(Entity nav, Characters name, bool selected)
{
    Entity item = kit.row(nav, float2(0, 56), float2(0, 0), 0);
    if (selected) kit.edge(item, ui.Bottom, ThemeAccent, 3);
    kit.words(item, name, 16, selected ? ThemeTextBright : ThemeTextDim, selected ? SansSemibold : Sans);
}

/// The page with its masthead, one of its sections selected: 0 Source to 5 Manual. Returns the row below it, which is empty.
public Entity addPage(uint section = 0)
{
    Entity page = kit.page(ui.Vertical, float2(Margin, 32), 0, ThemeSurface);
    FolioParts.page = page;
    Entity mast = kit.row(page, float2(0, 56), float2(0, 0), Gutter);
    kit.edge(mast, ui.Bottom, ThemeEdge);
    kit.wordsIn(mast, "Traversal", Narrow, TextLeft, 28, ThemeTextBright, SansSemibold);
    addSection(mast, "Source", section == 0);
    addSection(mast, "World", section == 1);
    addSection(mast, "Assets", section == 2);
    addSection(mast, "Graph", section == 3);
    addSection(mast, "Performance", section == 4);
    addSection(mast, "Manual", section == 5);
    kit.space(mast);
    kit.words(mast, "Search", 16, ThemeTextDim);
    kit.words(mast, "Revert", 16, ThemeTextDim);
    kit.button(mast, "Save", float2(88, 36), 0, Body, ThemePrimary, ThemeSurface, 0, SansSemibold);

    Entity main = kit.row(page, float2(0, 0), float2(0, 0), Gutter, ThemeNone, 0, ui.Stretch);
    kit.grow(main);
    return main;
}

void BuildMasthead()
{
    Entity main = addPage();
    FolioParts.left = kit.column(main, float2(Narrow, 0), float2(0, 32), 0);
    FolioParts.centre = kit.column(main, float2(Wide, 0), float2(0, 32), 0);
    FolioParts.right = kit.column(main, float2(Right, 0), float2(0, 32), 0);
}

/// A heading over a thin line of ink.
public void addHeading(Entity parent, Characters name, Characters end)
{
    Entity heading = kit.row(parent, float2(0, 28), float2(0, 0), 0, ThemeNone, 0, 0);
    kit.edge(heading, ui.Bottom, ThemeEdge);
    Entity label = kit.words(heading, name, Small, ThemeTextBright, SansSemibold);
    kit.grow(label);
    kit.words(heading, end, Small, ThemeTextMuted);
}

public void addEntry(Entity parent, Characters name, Text end, bool selected, bool ruled)
{
    Entity item = kit.row(parent, float2(0, 28), float2(0, 0), 0);
    if (ruled) kit.edge(item, ui.Bottom);
    Entity label = kit.words(item, name, Body, selected ? ThemeAccent : ThemeText, selected ? SansSemibold : Sans);
    kit.grow(label);
    cmd.SpawnChild(item, ui.Label, end, ui.Style(ThemeNone, selected ? ThemeAccent : ruled ? ThemeText : ThemeTextMuted, 0));
}

void BuildContents()
{
    addHeading(FolioParts.left, "Files", "Lines");
    kit.gap(FolioParts.left, 0, 4);
    for (uint i = 0; i < content.FileCount; i++)
        addEntry(FolioParts.left, content.fileName(i), content.numberText(content.fileLines(i), Small, TextRight), i == content.OpenFile, false);
    kit.gap(FolioParts.left, 0, 24);
    addHeading(FolioParts.left, "World", "1,284");
    kit.gap(FolioParts.left, 0, 4);
    for (uint i = 0; i < content.KindCount; i++)
        addEntry(FolioParts.left, content.kindName(i), makeText(content.kindTotal(i), Small, TextRight), i == 2, false);
}

void BuildSource()
{
    Entity head = kit.row(FolioParts.centre, float2(0, 0), float2(0, 0), 24, ThemeNone, 0, 1);
    Entity title = kit.column(head, float2(0, 0), float2(0, 0), 0);
    kit.grow(title);
    kit.words(title, "streams.xs", 48, ThemeTextBright, SansLight);
    kit.words(title, "51 lines, changed 2 minutes ago. Compiled in 0.4 s.", Body, ThemeTextDim);
    kit.words(head, "Code", Body, ThemeTextBright, SansSemibold);
    kit.words(head, "Graph", Body, ThemeTextDim);
    kit.words(head, "SPIR-V", Body, ThemeTextDim);
    kit.gap(FolioParts.centre, 0, 24);

    Entity body = kit.row(FolioParts.centre, float2(0, 0), float2(0, 0), 0, ThemeNone, 0, 0);
    Entity lines = kit.column(body, float2(640, 0), float2(0, 0), 0);
    source.codeLines(lines, 17, 43, 14, 22, 24, 33, ThemeInset);
    Entity notes = kit.column(body, float2(0, 0), float2(24, 0), 0);
    kit.grow(notes);
    kit.gap(notes, 0, 11 * 22);
    Entity note = kit.column(notes, float2(0, 0), float2(0, 0), 2);
    kit.words(note, "Line 29", Small, ThemeWarn, SansSemibold);
    kit.words(note, "Character.position is still", 14, ThemeText);
    kit.words(note, "the last frame's: MoveCharacter", 14, ThemeText);
    kit.words(note, "runs after this call.", 14, ThemeText);
}

void BuildFigure()
{
    game.addGame(FolioParts.right, float2(Right, 324), 0);
    Entity caption = kit.row(FolioParts.right, float2(0, 48), float2(0, 0), 16);
    Entity when = kit.words(caption, "Frame 1,099, at 4.58 seconds", Body, ThemeText);
    kit.grow(when);
    icons.addIcon(caption, icons.Shape::Restart, 18, ThemeText);
    icons.addIcon(caption, icons.Shape::StepBack, 18, ThemeText);
    kit.iconButton(caption, icons.Shape::Play, float2(36, 36), 16, ThemePrimary, ThemeSurface, 18);
    icons.addIcon(caption, icons.Shape::StepForward, 18, ThemeText);
    icons.addIcon(caption, icons.Shape::Expand, 18, ThemeText);
    kit.gap(FolioParts.right, 0, 16);
}

void BuildDetails()
{
    Entity both = kit.row(FolioParts.right, float2(0, 0), float2(0, 0), Gutter, ThemeNone, 0, 0);
    Entity left = kit.column(both, float2(0, 0), float2(0, 0), 0), right = kit.column(both, float2(0, 0), float2(0, 0), 0);
    kit.grow(left);
    kit.grow(right);
    addHeading(left, "StreamPath", "#32771");
    for (uint i = 0; i < content.FieldCount; i++) addEntry(left, content.fieldName(i), makeText(content.fieldValue(i), Body, TextRight), false, true);
    addHeading(right, "This frame", "1.58 of 4.17 ms");
    addEntry(right, "DrawWorld", content.costText(74, Body, TextRight), false, true);
    addEntry(right, "DrawStreams", content.costText(31, Body, TextRight), false, true);
    addEntry(right, "DrawHud", content.costText(12, Body, TextRight), false, true);
    addEntry(right, "MoveNotes", content.costText(11, Body, TextRight), false, true);
    addEntry(right, "HoldStreams", content.costText(9, Body, TextRight), true, true);
    addEntry(right, "Six more", content.costText(21, Body, TextRight), false, true);
    kit.gap(FolioParts.right, 0, 24);
    addHeading(FolioParts.right, "Stop the game when", "");
    Entity condition = kit.row(FolioParts.right, float2(0, 40), float2(0, 0), 16);
    kit.edge(condition, ui.Bottom);
    Entity field = kit.words(condition, "Play.combo == 0", Body, ThemeTextMuted);
    kit.grow(field);
    kit.words(condition, "Find before", Body, ThemeTextDim);
    kit.words(condition, "Find after", Body, ThemeTextDim);
}

public void BuildTimeline()
{
    Entity rows = kit.column(FolioParts.page, float2(0, 0), float2(0, 0), 0);
    kit.edge(rows, ui.Top, ThemeEdge);
    kit.gap(rows, 0, 8);
    Entity head = kit.row(rows, float2(0, 24), float2(0, 0), Gutter);
    kit.wordsIn(head, "Six seconds", Narrow, TextLeft, Small, ThemeTextBright, SansSemibold);
    Entity ruler = kit.column(head, float2(0, 24), float2(0, 0), 0);
    kit.grow(ruler);
    tracks.addRuler(ruler, 24, 12, ThemeTextMuted);
    for (uint i = 0; i < content.TrackCount; i++) {
        float height = i == 3 ? 36 : 20;
        Entity line = kit.row(rows, float2(0, height), float2(0, 0), Gutter);
        kit.wordsIn(line, content.trackName(i), Narrow, TextLeft, Small, ThemeTextDim);
        Entity marks = tracks.addTrack(line, i, height, 4, 0);
        kit.grow(marks);
    }
}
