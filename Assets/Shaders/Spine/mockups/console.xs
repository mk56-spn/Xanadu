module mockups.console;
using engine.text;
using ui.ui2d as ui;
using ui.icons as icons;
using ui.theme;
using mockups.kit as kit;
using mockups.content as content;
using mockups.source as source;
using mockups.tracks as tracks;
using mockups.game as game;

// 4 Console: a studio desk. Everything is in view at once, small and square, over a timeline as wide as the window that
// all of it follows. The pages at the bottom are whole layouts, one for each kind of work.

const float Seam = 2;                                     // between panels
const float Pad = 12;                                     // inside a panel
const float Head = 32, Line = 24;
const float FilesWidth = 232, CodeWidth = 612, GameWidth = 768, FieldsWidth = 302;
const float Body = 13, Small = 12;

singleton ConsoleParts { Entity page; Entity main; Entity game; }

public void SetColours()
{
    static const uint theme[22] = {
        0x181A1D, 0x101113, 0x26292E, 0x2D3036, 0x363A41, 0x3A2E17, 0xF2A93B, 0xD5D8DD, 0x9DA2AB, 0xFFFFFF, 0xF2A93B,
        0x383C43, 0x62C686, 0xF2A93B, 0xEE6A5F, 0x050506, 0x08090A, 0x24272B, 0x1F2125, 0x868C97, 0xF6F7F9, 0x2B2619
    };
    static const uint syntax[7] = { 0xD5D8DD, 0xF2A93B, 0x6FB9E8, 0xE8DDB5, 0xC79BE8, 0x6F757F, 0x9095A0 };
    static const uint rows[6] = { 0xD5D8DD, 0x4FA9A2, 0xD5D8DD, 0xF2A93B, 0x6FB9E8, 0x62C686 };
    kit.setTheme(theme);
    kit.setSyntax(syntax);
    kit.setTracks(rows);
}

public void Build() { BuildMenu(); BuildFiles(); BuildCode(); BuildGame(); BuildFields(); BuildTransport(); BuildTracks(); BuildPages(); }

singleton ConsoleTimeline { Entity panel; }

void BuildMenu()
{
    Entity page = kit.page(ui.Vertical, float2(0, 0), Seam, ThemeBackdrop);
    ConsoleParts.page = page;
    Entity bar = kit.row(page, float2(0, 32), float2(0, 0), 0, ThemeSurface);
    Entity left = kit.row(bar, float2(0, 32), float2(Pad, 0), 20);
    kit.grow(left);
    kit.words(left, "Xanadu", Body, ThemeAccent, SansBold);
    kit.words(left, "File", Body, ThemeText);
    kit.words(left, "Edit", Body, ThemeText);
    kit.words(left, "View", Body, ThemeText);
    kit.words(left, "Run", Body, ThemeText);
    kit.words(left, "Entity", Body, ThemeText);
    kit.words(left, "Window", Body, ThemeText);
    kit.words(left, "Help", Body, ThemeText);
    Entity name = kit.row(bar, float2(0, 32), float2(0, 0), 8);
    kit.words(name, "Traversal", Body, ThemeTextBright, SansSemibold);
    kit.words(name, "streams.xs, not saved", Body, ThemeTextDim);
    Entity right = kit.row(bar, float2(0, 32), float2(Pad, 0), 12, ThemeNone, 0, 0.5, 1);
    kit.grow(right);
    kit.words(right, "GPU", Small, ThemeTextMuted);
    kit.meter(right, 0.379, float2(120, 0), 8, ThemeGood, ThemeInset, 0, 0);
    kit.words(right, "1.58 / 4.17 ms", Small, ThemeText);

    Entity main = kit.row(page, float2(0, 0), float2(0, 0), Seam, ThemeNone, 0, ui.Stretch);
    kit.grow(main);
    ConsoleParts.main = main;
}

/// A panel with a header. Returns the header; the panel is its parent.
Entity addHead(Entity panel, Characters name, Characters second, Characters third)
{
    Entity head = kit.row(panel, float2(0, Head), float2(Pad, 0), 16, ThemeRaised);
    kit.words(head, name, Body, ThemeTextBright, SansSemibold);
    if (second.count != 0) kit.words(head, second, Body, ThemeTextMuted);
    if (third.count != 0) kit.words(head, third, Body, ThemeTextMuted);
    kit.space(head);
    return head;
}

void addLine(Entity list, Characters name, Text end, bool selected, uint colour)
{
    Entity item = kit.row(list, float2(0, Line), float2(Pad, 0), 8, selected ? ThemeSelectedRow : ThemeNone);
    if (selected) kit.edge(item, ui.Left, ThemeAccent, 2);
    Entity label = kit.words(item, name, Body, selected ? ThemeTextBright : colour);
    kit.grow(label);
    cmd.SpawnChild(item, ui.Label, end, ui.Style(ThemeNone, selected ? ThemeAccent : ThemeTextMuted, 0));
}

void BuildFiles()
{
    Entity side = kit.column(ConsoleParts.main, float2(FilesWidth, 0), float2(0, 0), Seam);
    Entity files = kit.column(side, float2(0, 0), float2(0, 0), 0, ThemeSurface);
    Entity head = addHead(files, "Files", "Assets", "");
    icons.addIcon(head, icons.Shape::Plus, 14, ThemeTextDim);
    kit.gap(files, 0, 4);
    for (uint i = 0; i < content.FileCount; i++)
        addLine(files, content.fileName(i), content.numberText(content.fileLines(i), Small, TextRight), i == content.OpenFile, ThemeText);
    kit.gap(files, 0, 4);
    Entity world = kit.column(side, float2(0, 0), float2(0, 0), 0, ThemeSurface);
    kit.grow(world);
    Entity worldHead = addHead(world, "World", "", "");
    kit.words(worldHead, "1,284", Small, ThemeTextMuted);
    kit.gap(world, 0, 4);
    for (uint i = 0; i < content.KindCount; i++) addLine(world, content.kindName(i), makeText(content.kindTotal(i), Small, TextRight), i == 2, ThemeText);
}

void BuildCode()
{
    Entity code = kit.column(ConsoleParts.main, float2(CodeWidth, 0), float2(0, 0), 0, ThemeSurface);
    Entity head = addHead(code, "streams.xs", "route.xs", "frame.xs");
    kit.words(head, "Code", Small, ThemeAccent, SansSemibold);
    kit.words(head, "Graph", Small, ThemeTextDim);
    kit.words(head, "SPIR-V", Small, ThemeTextDim);
    Entity lines = kit.column(code, float2(0, 0), float2(0, 8), 0);
    kit.grow(lines);
    source.codeLines(lines, 11, 42, 13, 18, 36, 33, ThemeButton);
    Entity foot = kit.row(code, float2(0, 28), float2(Pad, 0), 16);
    kit.edge(foot, ui.Top);
    Entity warnings = kit.row(foot, float2(0, 0), float2(0, 0), 6);
    icons.addIcon(warnings, icons.Shape::Warning, 13, ThemeWarn);
    kit.words(warnings, "29: Character.position is still the last frame's", Small, ThemeText);
    kit.space(foot);
    kit.words(foot, "34 : 26", Small, ThemeTextMuted);
}

void BuildGame()
{
    Entity middle = kit.column(ConsoleParts.main, float2(GameWidth, 0), float2(0, 0), Seam);
    Entity view = kit.column(middle, float2(0, 0), float2(0, 0), 0, ThemeSurface);
    Entity head = addHead(view, "Game", "Compare", "");
    kit.words(head, "1080p", Small, ThemeTextDim);
    kit.words(head, "Fit", Small, ThemeAccent, SansSemibold);
    icons.addIcon(head, icons.Shape::Target, 14, ThemeTextDim);
    icons.addIcon(head, icons.Shape::Picture, 14, ThemeTextDim);
    icons.addIcon(head, icons.Shape::Expand, 14, ThemeTextDim);
    game.addGame(view, float2(GameWidth, 432), 0);

    Entity calls = kit.column(middle, float2(0, 0), float2(0, 0), 0, ThemeSurface);
    kit.grow(calls);
    Entity callHead = addHead(calls, "Calls", "Output", "Data");
    kit.words(callHead, "ms on the GPU", Small, ThemeTextMuted);
    Entity both = kit.row(calls, float2(0, 0), float2(Pad, 4), 24, ThemeNone, 0, 0);
    Entity left = kit.column(both, float2(0, 0), float2(0, 0), 0), right = kit.column(both, float2(0, 0), float2(0, 0), 0);
    kit.grow(left);
    kit.grow(right);
    for (uint i = 0; i < content.CallCount; i++) {
        bool selected = i == content.SelectedCall;
        Entity call = kit.row(i < 6 ? left : right, float2(0, 20), float2(0, 0), 8);
        kit.wordsIn(call, content.callName(i), 104, TextLeft, Small, selected ? ThemeAccent : ThemeText);
        Entity bar = kit.meter(call, float(content.callCost(i)) / 74, float2(0, 0), 8, selected ? ThemeAccent : ThemeTextMuted, ThemeInset, 0, 0);
        kit.grow(bar);
        cmd.SpawnChild(call, ui.Label, content.costText(content.callCost(i), Small, TextRight), ui.Style(ThemeNone, selected ? ThemeAccent : ThemeTextDim, 0), ui.Box(float2(28, 0)));
    }
    Entity whole = kit.row(right, float2(0, 20), float2(0, 0), 8);
    kit.wordsIn(whole, "The whole frame", 104, TextLeft, Small, ThemeTextBright);
    Entity budget = kit.meter(whole, 0.379, float2(0, 0), 8, ThemeGood, ThemeInset, 0, 0);
    kit.grow(budget);
    kit.wordsIn(whole, "1.58", 28, TextRight, Small, ThemeTextBright);
}

/// A value over a bar that shows where it is in its range, to drag.
void addDrag(Entity list, Characters name, Characters value, float share)
{
    Entity field = kit.row(list, float2(0, 28), float2(Pad, 0), 8);
    kit.wordsIn(field, name, 80, TextLeft, Small, ThemeTextDim);
    Entity box = kit.row(field, float2(0, 22), float2(0, 0), 0, ThemeInset, 0, ui.Stretch);
    kit.grow(box);
    if (share > 0) {
        Entity bar = kit.column(box, float2(0, 0), float2(0, 0), 0, ThemeSelected);
        kit.edge(bar, ui.Right, ThemeAccent);
        kit.grow(bar, share);
        Entity rest = kit.row(box, float2(0, 0), float2(8, 0), 0, ThemeNone, 0, 0.5, 1);
        kit.grow(rest, 1 - share);
        kit.words(rest, value, Small, ThemeText);
    }
    else {
        Entity rest = kit.row(box, float2(0, 0), float2(8, 0), 0, ThemeNone, 0, 0.5, 1);
        kit.grow(rest);
        kit.words(rest, value, Small, ThemeText);
    }
}

void addGroup(Entity list, Characters name)
{
    Entity head = kit.row(list, float2(0, 28), float2(Pad, 0), 6);
    icons.addIcon(head, icons.Shape::ChevronDown, 10, ThemeTextMuted);
    kit.words(head, name, Small, ThemeTextBright, SansSemibold);
}

void addSwitch(Entity list, Characters name, bool on)
{
    Entity field = kit.row(list, float2(0, 28), float2(Pad, 0), 8);
    kit.wordsIn(field, name, 80, TextLeft, Small, ThemeTextDim);
    kit.toggle(field, on, float2(28, 16));
}

void BuildFields()
{
    Entity panel = kit.column(ConsoleParts.main, float2(FieldsWidth, 0), float2(0, 0), 0, ThemeSurface);
    Entity head = addHead(panel, "StreamPath", "", "");
    kit.words(head, "#32771", Small, ThemeTextMuted);
    kit.gap(panel, 0, 4);
    addGroup(panel, "Stream");
    addDrag(panel, "beat", "12.00", 0.40);
    addDrag(panel, "length", "8.00", 0.50);
    addDrag(panel, "arm", "2", 0.66);
    kit.gap(panel, 0, 4);
    kit.rule(panel, 0, 1);
    addGroup(panel, "Reach");
    addDrag(panel, "head x", "412.0", 0.71);
    addDrag(panel, "head y", "–86.5", 0.42);
    addDrag(panel, "stretch", "0.18", 0.18);
    kit.gap(panel, 0, 4);
    kit.rule(panel, 0, 1);
    addGroup(panel, "DrawOrder");
    addDrag(panel, "order", "4", 0);
    kit.gap(panel, 0, 4);
    kit.rule(panel, 0, 1);
    addGroup(panel, "Tags");
    addSwitch(panel, "Active", true);
    addSwitch(panel, "Muted", false);
    kit.gap(panel, 0, 4);
    kit.rule(panel, 0, 1);
    addGroup(panel, "Calls that use it");
    for (uint i = 2; i < 5; i++) {
        Entity call = kit.row(panel, float2(0, 24), float2(Pad, 0), 8);
        Entity name = kit.words(call, content.callName(i), Small, i == content.SelectedCall ? ThemeAccent : ThemeText);
        kit.grow(name);
        kit.words(call, i == content.SelectedCall ? "writes" : "reads", Small, ThemeTextMuted);
    }
    kit.gap(panel, 0, 4);
    kit.rule(panel, 0, 1);
    addGroup(panel, "Stop when");
    Entity stop = kit.row(panel, float2(0, 28), float2(Pad, 0), 8);
    Entity field = kit.row(stop, float2(0, 22), float2(8, 0), 0, ThemeInset);
    kit.grow(field);
    kit.words(field, "Play.combo == 0", Small, ThemeText);
    kit.button(stop, "Find", float2(48, 22), 0, Small, ThemeButton, ThemeText, 0);
}

void addKey(Entity bar, icons.Shape shape, bool main)
{
    kit.iconButton(bar, shape, float2(main ? 56 : 36, 28), 14, main ? ThemePrimary : ThemeButton, main ? ThemeBackdrop : ThemeText, 0, main ? 2 : 1.5);
}

void BuildTransport()
{
    Entity panel = kit.column(ConsoleParts.page, float2(0, 0), float2(0, 0), 0, ThemeSurface);
    ConsoleTimeline.panel = panel;
    Entity bar = kit.row(panel, float2(0, 44), float2(0, 0), 0, ThemeRaised);
    Entity left = kit.row(bar, float2(0, 44), float2(Pad, 0), 12);
    kit.grow(left);
    kit.words(left, "00:04.58", 24, ThemeAccent, SansSemibold);
    kit.words(left, "Frame 1,099 of 1,440", Small, ThemeTextDim);
    Entity keys = kit.row(bar, float2(0, 44), float2(0, 0), Seam);
    addKey(keys, icons.Shape::Restart, false);
    addKey(keys, icons.Shape::StepBack, false);
    addKey(keys, icons.Shape::Play, true);
    addKey(keys, icons.Shape::StepForward, false);
    addKey(keys, icons.Shape::Skip, false);
    addKey(keys, icons.Shape::Record, false);
    Entity right = kit.row(bar, float2(0, 44), float2(Pad, 0), 12, ThemeNone, 0, 0.5, 1);
    kit.grow(right);
    kit.words(right, "Follow", Small, ThemeText);
    kit.toggle(right, true, float2(28, 16));
    kit.gap(right, 4, 0);
    kit.words(right, "Zoom", Small, ThemeText);
    kit.meter(right, 0.35, float2(120, 0), 4, ThemeTextDim, ThemeInset, 12);
}

void BuildTracks()
{
    Entity rulerRow = kit.row(ConsoleTimeline.panel, float2(0, 24), float2(0, 0), Seam);
    kit.gap(rulerRow, FilesWidth, 24);
    Entity ruler = kit.column(rulerRow, float2(0, 24), float2(0, 0), 0);
    kit.grow(ruler);
    tracks.addRuler(ruler, 24, 11, ThemeTextMuted);
    static const float heights[6] = { 36, 52, 28, 72, 40, 52 };
    for (uint i = 0; i < content.TrackCount; i++) {
        Entity line = kit.row(ConsoleTimeline.panel, float2(0, heights[i]), float2(0, 0), Seam);
        kit.edge(line, ui.Top);
        Entity name = kit.row(line, float2(FilesWidth, heights[i]), float2(Pad, 0), 10);
        kit.swatch(name, i, float2(4, heights[i] - 16), 0);
        Entity label = kit.words(name, content.trackName(i), Body, ThemeText);
        kit.grow(label);
        icons.addIcon(name, icons.Shape::Eye, 14, ThemeTextMuted);
        Entity marks = tracks.addTrack(line, i, heights[i], 6, 0);
        kit.grow(marks);
    }
}

void addPage(Entity bar, icons.Shape shape, Characters name, bool selected)
{
    Entity item = kit.row(bar, float2(120, 40), float2(0, 0), 8, selected ? ThemeRaised : ThemeNone, 0, 0.5, 0.5);
    if (selected) kit.edge(item, ui.Top, ThemeAccent, 2);
    icons.addIcon(item, shape, 16, selected ? ThemeAccent : ThemeTextDim);
    kit.words(item, name, Body, selected ? ThemeTextBright : ThemeTextDim, selected ? SansSemibold : Sans);
}

void BuildPages()
{
    Entity bar = kit.row(ConsoleParts.page, float2(0, 40), float2(0, 0), 0, ThemeSurface);
    Entity left = kit.row(bar, float2(0, 40), float2(Pad, 0), 6);
    kit.grow(left);
    icons.addIcon(left, icons.Shape::Check, 14, ThemeGood);
    kit.words(left, "Compiled in 0.4 s", Small, ThemeTextDim);
    addPage(bar, icons.Shape::Code, "Write", true);
    addPage(bar, icons.Shape::Play, "Play", false);
    addPage(bar, icons.Shape::Sliders, "Inspect", false);
    addPage(bar, icons.Shape::Gauge, "Measure", false);
    addPage(bar, icons.Shape::Picture, "Assets", false);
    addPage(bar, icons.Shape::Book, "Manual", false);
    Entity right = kit.row(bar, float2(0, 40), float2(Pad, 0), 8, ThemeNone, 0, 0.5, 1);
    kit.grow(right);
    kit.button(right, "Revert", float2(72, 26), 0, Small, ThemeButton, ThemeText, 0);
    kit.button(right, "Save", float2(72, 26), 0, Small, ThemePrimary, ThemeBackdrop, 0, SansSemibold);
}
