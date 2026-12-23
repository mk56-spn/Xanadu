module mockups.frosted;
using engine.text;
using ui.ui2d as ui;
using ui.icons as icons;
using ui.theme;
using mockups.kit as kit;
using mockups.content as content;
using mockups.source as source;
using mockups.tracks as tracks;
using mockups.game as game;
using mockups.glass as glass;
using mockups.folio as folio;

// 8 Frosted folio: Stage's layout set as Folio is. The game fills the window, and the page is cut into sheets of frosted glass
// that float over it, with Folio's colours, type and ruled lists. A note hangs in the margin of the source, over the game.

const float Margin = 24, Gap = 16;                  // round the window, and between two sheets
const float Pad = 20, Round = 6;
const float SideWidth = 288, CodeWidth = 704;
const float Body = 15, Small = 13;
const float LineHeight = 21;
const uint FirstLine = 7, LastLine = 45, CaretLine = 33, NoteLine = 28;
const float2 Shift = float2(-236, -30);
// How much of the game shows through: least under the source, which is read the most.
const float Thin = 0.62, Thick = 0.40;

/// The accent where it is drawn straight on the game.
const uint InGame = ThemeSelectedRow;

singleton FrostedParts { Entity over; Entity left; Entity main; Entity side; Entity upper; }

public void SetColours()
{
    folio.setPalette();
    glass.Glass.white = 0;
    Theme.colours[InGame] = Theme.colours[ThemeAccent];
    Theme.colours[ThemeInset] = float4(0.88, 0.60, 0.33, 0.13);
    Theme.colours[ThemeHairline] = float4(0.89, 0.78, 0.62, 0.16);
}

/// The same page in Folio's first colours: ink on white glass. The inks are deeper than on paper, as the glass is dimmer.
public void SetWhiteColours()
{
    folio.setWhitePalette();
    glass.Glass.white = 1;
    Theme.colours[InGame] = kit.hex(0xFF8A5C);
    Theme.colours[ThemeTextDim] = kit.hex(0x4C463C);
    Theme.colours[ThemeTextMuted] = kit.hex(0x565046);
    Theme.colours[ThemeAccent] = kit.hex(0x94240E);
    Theme.colours[ThemeWarn] = kit.hex(0x94240E);
    Theme.colours[ThemeInset] = float4(0.45, 0.30, 0.12, 0.13);
    Theme.colours[ThemeHairline] = float4(0.24, 0.19, 0.12, 0.20);
    static const uint syntax[7] = { 0x2B2823, 0x8E2613, 0x174F5E, 0x14120F, 0x6B4400, 0x565046, 0x4C463C };
    static const uint rows[6] = { 0x2B2823, 0x6E675A, 0x2B2823, 0x1F5C6B, 0xA87421, 0x565046 };
    kit.setSyntax(syntax);
    kit.setTracks(rows);
}

public void Build() { BuildStage(); BuildMark(); BuildMasthead(); BuildFiles(); BuildEntity(); BuildSource(); BuildNote(); BuildTimeline(); }

void BuildStage()
{
    glass.addBackdrop(Shift);
    Entity page = cmd.Spawn(ui.Widget, ui.Grow(1), ui.Box(float2(0, 0)), ui.Style(ThemeBackdrop, ThemeText, 0));
    game.addGame(page, float2(0, 0), 0, Shift);
    FrostedParts.over = kit.column(page, float2(0, 0), float2(Margin, Margin), Gap);
}

void addSection(Entity nav, Characters name, bool selected)
{
    Entity item = kit.row(nav, float2(0, 56), float2(0, 0), 0);
    if (selected) kit.edge(item, ui.Bottom, ThemeAccent, 3);
    kit.words(item, name, 16, selected ? ThemeTextBright : ThemeTextDim, selected ? SansSemibold : Sans);
}

void BuildMasthead()
{
    Entity sheet = glass.pane(FrostedParts.over, float2(0, 56), float2(Pad, 0), 0, Round, Thin);
    Entity mast = kit.row(sheet, float2(0, 56), float2(0, 0), 28);
    kit.wordsIn(mast, "Traversal", SideWidth + Gap - 28, TextLeft, 24, ThemeTextBright, SansSemibold);
    addSection(mast, "Source", true);
    addSection(mast, "World", false);
    addSection(mast, "Assets", false);
    addSection(mast, "Graph", false);
    addSection(mast, "Performance", false);
    addSection(mast, "Manual", false);
    kit.space(mast);
    kit.words(mast, "1.58 of 4.17 ms", Body, ThemeTextDim);
    kit.words(mast, "Search", 16, ThemeTextDim);
    kit.words(mast, "Revert", 16, ThemeTextDim);
    kit.button(mast, "Save", float2(80, 34), 0, Body, ThemePrimary, ThemeSurface, 3, SansSemibold);

    Entity main = kit.row(FrostedParts.over, float2(0, 0), float2(0, 0), Gap, ThemeNone, 0, ui.Stretch);
    kit.grow(main);
    FrostedParts.main = main;
    FrostedParts.left = kit.column(main, float2(0, 0), float2(0, 0), Gap);
    kit.grow(FrostedParts.left);
    FrostedParts.upper = kit.row(FrostedParts.left, float2(0, 0), float2(0, 0), Gap, ThemeNone, 0, 0);
    kit.grow(FrostedParts.upper);
    FrostedParts.side = kit.column(FrostedParts.upper, float2(SideWidth, 0), float2(0, 0), Gap);
}

/// A heading over a thin line.
void addHeading(Entity parent, Characters name, Characters end)
{
    Entity heading = kit.row(parent, float2(0, 28), float2(0, 0), 0, ThemeNone, 0, 0);
    kit.edge(heading, ui.Bottom, ThemeEdge);
    Entity label = kit.words(heading, name, Small, ThemeTextBright, SansSemibold);
    kit.grow(label);
    kit.words(heading, end, Small, ThemeTextMuted);
}

void BuildFiles()
{
    Entity sheet = glass.pane(FrostedParts.side, float2(0, 0), float2(Pad, 14), 0, Round, Thin);
    addHeading(sheet, "Files", "Lines");
    kit.gap(sheet, 0, 4);
    for (uint i = 0; i < content.FileCount; i++) {
        bool open = i == content.OpenFile;
        Entity item = kit.row(sheet, float2(0, 28), float2(0, 0), 0);
        Entity label = kit.words(item, content.fileName(i), Body, open ? ThemeAccent : ThemeText, open ? SansSemibold : Sans);
        kit.grow(label);
        cmd.SpawnChild(item, ui.Label, content.numberText(content.fileLines(i), Small, TextRight), ui.Style(ThemeNone, open ? ThemeAccent : ThemeTextMuted, 0));
    }
}

void BuildEntity()
{
    Entity sheet = glass.pane(FrostedParts.side, float2(0, 0), float2(Pad, 14), 0, Round, Thin);
    addHeading(sheet, "StreamPath", "#32771");
    for (uint i = 0; i < content.FieldCount; i++) {
        Entity item = kit.row(sheet, float2(0, 28), float2(0, 0), 0);
        if (i + 1 < content.FieldCount) kit.edge(item, ui.Bottom);
        Entity label = kit.words(item, content.fieldName(i), Body);
        kit.grow(label);
        kit.words(item, content.fieldValue(i), Body);
    }
}

void BuildSource()
{
    Entity sheet = glass.pane(FrostedParts.main, float2(CodeWidth, 0), float2(0, 20), 0, Round, Thick);
    Entity head = kit.row(sheet, float2(0, 0), float2(28, 0), 24, ThemeNone, 0, 1);
    Entity title = kit.column(head, float2(0, 0), float2(0, 0), 0);
    kit.grow(title);
    kit.words(title, "streams.xs", 40, ThemeTextBright, SansLight);
    kit.words(title, "51 lines, changed 2 minutes ago. Compiled in 0.4 s.", Body, ThemeTextDim);
    kit.words(head, "Code", Body, ThemeTextBright, SansSemibold);
    kit.words(head, "Graph", Body, ThemeTextDim);
    kit.words(head, "SPIR-V", Body, ThemeTextDim);
    kit.gap(sheet, 0, 18);
    source.codeLines(sheet, FirstLine, LastLine, 14, LineHeight, 52, CaretLine, ThemeInset);
}

/// The note on a line of the source: a slip of glass beside the sheet, level with its line.
void BuildNote()
{
    kit.space(FrostedParts.upper);
    Entity margin = kit.column(FrostedParts.upper, float2(244, 0), float2(0, 0), 0);
    kit.gap(margin, 0, 20 + 53 + 20 + 18 + float(NoteLine - FirstLine) * LineHeight - 12);
    Entity slip = glass.pane(margin, float2(0, 0), float2(16, 12), 2, Round, Thin);
    kit.words(slip, "Line 29", Small, ThemeWarn, SansSemibold);
    kit.words(slip, "Character.position is still", 14, ThemeText);
    kit.words(slip, "the last frame's: MoveCharacter", 14, ThemeText);
    kit.words(slip, "runs after this call.", 14, ThemeText);
}

void BuildTimeline()
{
    Entity sheet = glass.pane(FrostedParts.left, float2(0, 0), float2(Pad, 14), 0, Round, Thin);
    Entity both = kit.row(sheet, float2(0, 0), float2(0, 0), 28);
    Entity left = kit.column(both, float2(176, 0), float2(0, 0), 12, ThemeNone, 0, 0);
    Entity time = kit.column(left, float2(0, 0), float2(0, 0), 0);
    kit.words(time, "4.58 seconds", 28, ThemeTextBright, SansLight);
    kit.words(time, "Frame 1,099", Small, ThemeTextDim);
    Entity buttons = kit.row(left, float2(0, 0), float2(0, 0), 18);
    kit.iconButton(buttons, icons.Shape::Play, float2(40, 40), 17, ThemePrimary, ThemeSurface, 20);
    icons.addIcon(buttons, icons.Shape::StepBack, 18, ThemeText);
    icons.addIcon(buttons, icons.Shape::StepForward, 18, ThemeText);
    icons.addIcon(buttons, icons.Shape::Restart, 18, ThemeText);

    Entity rows = kit.column(both, float2(0, 0), float2(0, 0), 0);
    kit.grow(rows);
    Entity head = kit.row(rows, float2(0, 22), float2(0, 0), 0);
    kit.gap(head, 84, 0);
    Entity ruler = kit.column(head, float2(0, 22), float2(0, 0), 0);
    kit.grow(ruler);
    tracks.addRuler(ruler, 22, 12, ThemeTextMuted);
    for (uint i = 0; i < content.TrackCount; i++) {
        float height = i == 3 ? 36 : 20;
        Entity line = kit.row(rows, float2(0, height), float2(0, 0), 0);
        kit.wordsIn(line, content.trackName(i), 84, TextLeft, Small, ThemeTextDim);
        Entity marks = tracks.addTrack(line, i, height, 4, 0);
        kit.grow(marks);
    }
}

/// The selected entity's frame and name, in the game.
void BuildMark()
{
    float2 at = game.SelectedHead + float2(960, 540) + Shift;
    Entity frame = kit.column(FrostedParts.over, float2(68, 68), float2(0, 0), 0, ThemeNone, Round);
    kit.edge(frame, ui.AllSides, InGame, 2);
    kit.place(frame, at.x - 34, at.y - 34);
    Entity slip = glass.pane(FrostedParts.over, float2(0, 28), float2(12, 4), 0, 4, Thin);
    kit.place(slip, at.x - 34, at.y - 34 - 36);
    kit.words(slip, "StreamPath", Small, ThemeAccent, SansSemibold);
}
