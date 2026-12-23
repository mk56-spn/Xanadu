module mockups.stage;
using engine.text;
using ui.ui2d as ui;
using ui.icons as icons;
using ui.theme;
using mockups.kit as kit;
using mockups.content as content;
using mockups.source as source;
using mockups.tracks as tracks;
using mockups.game as game;

// 2 Stage: the game fills the window and the tools float over it, on dark glass. What you make is the largest thing on the
// screen, and any panel can be put away.

const float Margin = 24, Gap = 16;     // round the window, and between two panels
const float Pad = 16;                  // inside a panel
const float Round = 16;
const float SideWidth = 288, CodeWidth = 640;
const float Body = 14, Small = 13;

singleton StageParts { Entity over; Entity left; Entity main; Entity side; }

public void SetColours()
{
    static const uint theme[22] = {
        0x0D111D, 0x05070D, 0x232A3C, 0x2A3247, 0x323B53, 0x1D3B47, 0xF4F7FC, 0xDDE3EF, 0xA3ACC0, 0xFFFFFF, 0x67E0EA,
        0x3A4460, 0x7BE0A5, 0xFFB366, 0xFF7D92, 0x05070D, 0x05070D, 0xFFFFFF, 0x161C2C, 0x7A849B, 0xFFFFFF, 0x19333F
    };
    static const uint syntax[7] = { 0xDDE3EF, 0x8FB4FF, 0x67E0EA, 0xFFD08A, 0xFF9FAE, 0x76819A, 0x98A2B8 };
    static const uint rows[6] = { 0xDDE3EF, 0x8FB4FF, 0xA3ACC0, 0x67E0EA, 0xFFA852, 0x7BE0A5 };
    kit.setTheme(theme);
    kit.setSyntax(syntax);
    kit.setTracks(rows);
    Theme.colours[ThemeSurface].a = 0.90;
    Theme.colours[ThemeInset].a = 0.55;
    Theme.colours[ThemeHairline].a = 0.09;
}

public void Build() { BuildStage(); BuildTop(); BuildFiles(); BuildInspector(); BuildCode(); BuildTransport(); BuildMark(); }

/// A floating panel.
void lift(Entity panel) { kit.edge(panel); kit.shadow(panel, 20, 4, 0.45); }

void BuildStage()
{
    Entity page = cmd.Spawn(ui.Widget, ui.Grow(1), ui.Box(float2(0, 0)), ui.Style(ThemeBackdrop, ThemeText, 0));
    game.addGame(page, float2(0, 0), 0, float2(-250, -36));
    StageParts.over = kit.column(page, float2(0, 0), float2(Margin, Margin), Gap);
}

void addMode(Entity parent, icons.Shape shape, Characters name, bool selected)
{
    Entity mode = kit.row(parent, float2(0, 36), float2(14, 0), 8, selected ? ThemePrimary : ThemeNone, 18);
    icons.addIcon(mode, shape, 16, selected ? ThemeBackdrop : ThemeTextDim);
    kit.words(mode, name, Body, selected ? ThemeBackdrop : ThemeText, selected ? SansSemibold : Sans);
}

void BuildTop()
{
    Entity top = kit.row(StageParts.over, float2(0, 48), float2(0, 0), 0);
    Entity left = kit.row(top, float2(0, 48), float2(0, 0), 0);
    kit.grow(left);
    Entity project = kit.row(left, float2(0, 48), float2(6, 0), 12, ThemeSurface, 24);
    lift(project);
    Entity mark = kit.row(project, float2(36, 36), float2(0, 0), 0, ThemeAccent, 18, 0.5, 0.5);
    kit.words(mark, "X", 18, ThemeBackdrop, SansBold);
    Entity name = kit.row(project, float2(0, 0), float2(0, 0), 8);
    kit.words(name, "Traversal", 16, ThemeTextBright, SansSemibold);
    icons.addIcon(name, icons.Shape::ChevronDown, 12, ThemeTextDim);
    kit.gap(project, 2, 0);

    Entity modes = kit.row(top, float2(0, 48), float2(6, 0), 2, ThemeSurface, 24);
    lift(modes);
    addMode(modes, icons.Shape::Code, "Write", true);
    addMode(modes, icons.Shape::Play, "Play", false);
    addMode(modes, icons.Shape::Graph, "Graph", false);
    addMode(modes, icons.Shape::Gauge, "Measure", false);
    addMode(modes, icons.Shape::Book, "Learn", false);

    Entity right = kit.row(top, float2(0, 48), float2(0, 0), 0, ThemeNone, 0, 0.5, 1);
    kit.grow(right);
    Entity state = kit.row(right, float2(0, 48), float2(6, 0), 12, ThemeSurface, 24);
    lift(state);
    kit.gap(state, 2, 0);
    kit.words(state, "1.58 ms", Body, ThemeTextBright, SansSemibold);
    kit.meter(state, 0.379, float2(96, 0), 6, ThemeGood, ThemeButton);
    kit.words(state, "4.17", Body, ThemeTextDim);
    kit.iconButton(state, icons.Shape::Undo, float2(36, 36), 18, ThemeButton, ThemeText, 18);
    kit.button(state, "Save", float2(80, 36), 0, Body, ThemePrimary, ThemeBackdrop, 18, SansSemibold);

    Entity main = kit.row(StageParts.over, float2(0, 0), float2(0, 0), Gap, ThemeNone, 0, ui.Stretch);
    kit.grow(main);
    StageParts.main = main;
    Entity left2 = kit.column(main, float2(0, 0), float2(0, 0), Gap);
    kit.grow(left2);
    StageParts.left = left2;
    Entity upper = kit.row(left2, float2(0, 0), float2(0, 0), Gap, ThemeNone, 0, 0);
    kit.grow(upper);
    StageParts.side = kit.column(upper, float2(SideWidth, 0), float2(0, 0), Gap);
}

void BuildFiles()
{
    Entity files = kit.column(StageParts.side, float2(0, 0), float2(8, 8), 0, ThemeSurface, Round);
    lift(files);
    Entity tabs = kit.row(files, float2(0, 36), float2(0, 0), 4);
    kit.button(tabs, "Files", float2(60, 32), 0, Small, ThemeButton, ThemeTextBright, 10, SansSemibold);
    kit.button(tabs, "World", float2(60, 32), 0, Small, ThemeNone, ThemeTextDim, 10);
    kit.button(tabs, "Assets", float2(60, 32), 0, Small, ThemeNone, ThemeTextDim, 10);
    kit.space(tabs);
    kit.iconButton(tabs, icons.Shape::Plus, float2(32, 32), 16, ThemeNone, ThemeTextDim, 10);
    kit.gap(files, 0, 4);
    for (uint i = 0; i < content.FileCount; i++) {
        bool open = i == content.OpenFile;
        Entity item = kit.row(files, float2(0, 28), float2(12, 0), 8, open ? ThemeSelectedRow : ThemeNone, 10);
        Entity name = kit.words(item, content.fileName(i), Body, open ? ThemeTextBright : ThemeText, open ? SansSemibold : Sans);
        kit.grow(name);
        if (open) kit.dot(item, float2(6, 6), ThemeWarn);
        cmd.SpawnChild(item, ui.Label, content.numberText(content.fileLines(i), Small, TextRight), ui.Style(ThemeNone, ThemeTextMuted, 0));
    }
}

void BuildInspector()
{
    Entity card = kit.column(StageParts.side, float2(0, 0), float2(Pad, 12), 0, ThemeSurface, Round);
    lift(card);
    Entity head = kit.row(card, float2(0, 32), float2(0, 0), 8);
    kit.dot(head, float2(8, 8), ThemeAccent);
    kit.words(head, "StreamPath", Body, ThemeTextBright, SansSemibold);
    kit.space(head);
    kit.words(head, "#32771", Small, ThemeTextMuted);
    kit.gap(card, 0, 4);
    for (uint i = 0; i < content.FieldCount; i++) {
        Entity field = kit.row(card, float2(0, 32), float2(0, 0), 12);
        kit.edge(field, ui.Top);
        kit.wordsIn(field, content.fieldName(i), 64, TextLeft, Small, ThemeTextDim);
        if (i == 3 || i == 5) kit.space(field);
        else {
            float share = i == 0 ? 0.40 : i == 1 ? 0.50 : i == 2 ? 1.0 : 0.18;
            Entity bar = kit.meter(field, share, float2(0, 0), 4, ThemeAccent, ThemeButton, 12);
            kit.grow(bar);
        }
        kit.wordsIn(field, content.fieldValue(i), i == 3 ? 88 : 40, TextRight, Small, ThemeText);
    }
}

void BuildCode()
{
    Entity code = kit.column(StageParts.main, float2(CodeWidth, 0), float2(0, 0), 0, ThemeSurface, Round);
    lift(code);
    Entity bar = kit.row(code, float2(0, 52), float2(8, 0), 4);
    kit.edge(bar, ui.Bottom);
    kit.button(bar, "streams.xs", float2(0, 36), 14, Body, ThemeButton, ThemeTextBright, 10, SansSemibold);
    kit.button(bar, "route.xs", float2(0, 36), 14, Body, ThemeNone, ThemeTextDim, 10);
    kit.button(bar, "frame.xs", float2(0, 36), 14, Body, ThemeNone, ThemeTextDim, 10);
    kit.space(bar);
    kit.iconButton(bar, icons.Shape::Columns, float2(36, 36), 16, ThemeNone, ThemeTextDim, 10);
    kit.iconButton(bar, icons.Shape::Close, float2(36, 36), 16, ThemeNone, ThemeTextDim, 10);

    Entity lines = kit.column(code, float2(0, 0), float2(0, 12), 0);
    kit.grow(lines);
    source.codeLines(lines, 7, 46, Body, 21, 44, 33, ThemeRaised);

    Entity foot = kit.row(code, float2(0, 40), float2(Pad, 0), 16);
    kit.edge(foot, ui.Top);
    Entity done = kit.row(foot, float2(0, 0), float2(0, 0), 6);
    icons.addIcon(done, icons.Shape::Check, 14, ThemeGood);
    kit.words(done, "Compiled in 0.4 s", Small, ThemeTextDim);
    Entity warnings = kit.row(foot, float2(0, 0), float2(0, 0), 6);
    icons.addIcon(warnings, icons.Shape::Warning, 14, ThemeWarn);
    kit.words(warnings, "2 warnings", Small, ThemeTextDim);
    kit.space(foot);
    kit.words(foot, "Line 34, column 26", Small, ThemeTextMuted);
}

void BuildTransport()
{
    Entity dock = kit.row(StageParts.left, float2(0, 0), float2(20, 14), 24, ThemeSurface, Round);
    lift(dock);
    Entity left = kit.column(dock, float2(200, 0), float2(0, 0), 14, ThemeNone, 0, 0);
    Entity time = kit.row(left, float2(0, 0), float2(0, 0), 8, ThemeNone, 0, 1);
    kit.words(time, "4.58 s", 28, ThemeTextBright, SansLight);
    Entity frame = kit.row(time, float2(0, 26), float2(0, 0), 0, ThemeNone, 0, 0);
    kit.words(frame, "frame 1,099", Small, ThemeTextMuted);
    Entity buttons = kit.row(left, float2(0, 0), float2(0, 0), 8);
    kit.iconButton(buttons, icons.Shape::Play, float2(48, 48), 20, ThemePrimary, ThemeBackdrop, 24, 2);
    kit.iconButton(buttons, icons.Shape::StepBack, float2(36, 36), 16, ThemeButton, ThemeText, 18);
    kit.iconButton(buttons, icons.Shape::StepForward, float2(36, 36), 16, ThemeButton, ThemeText, 18);
    kit.iconButton(buttons, icons.Shape::Restart, float2(36, 36), 16, ThemeButton, ThemeText, 18);

    Entity rows = kit.column(dock, float2(0, 0), float2(0, 0), 0);
    kit.grow(rows);
    Entity head = kit.row(rows, float2(0, 22), float2(0, 0), 0);
    kit.gap(head, 88, 0);
    Entity ruler = kit.column(head, float2(0, 22), float2(0, 0), 0);
    kit.grow(ruler);
    tracks.addRuler(ruler, 22, 12, ThemeTextMuted);
    for (uint i = 0; i < content.TrackCount; i++) {
        float height = i == 3 ? 38 : 20;
        Entity line = kit.row(rows, float2(0, height), float2(0, 0), 0);
        kit.wordsIn(line, content.trackName(i), 88, TextLeft, Small, ThemeTextDim);
        Entity marks = tracks.addTrack(line, i, height, 4, 3);
        kit.grow(marks);
    }
}

/// The selected entity's frame and name, in the game.
void BuildMark()
{
    float2 at = game.SelectedHead + float2(960 - 250, 540 - 36) - float2(Margin, Margin);
    Entity frame = kit.column(StageParts.over, float2(64, 64), float2(0, 0), 0, ThemeNone, 12);
    kit.edge(frame, ui.AllSides, ThemeAccent, 1.5);
    kit.place(frame, at.x + Margin - 32, at.y + Margin - 32);
    Entity tag = kit.row(StageParts.over, float2(0, 26), float2(10, 0), 0, ThemeAccent, 13);
    kit.place(tag, at.x + Margin - 32, at.y + Margin - 32 - 34);
    kit.words(tag, "StreamPath #32771", 12, ThemeBackdrop, SansSemibold);
}
