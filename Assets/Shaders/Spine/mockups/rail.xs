module mockups.rail;
using engine.text;
using ui.ui2d as ui;
using ui.icons as icons;
using ui.theme;
using mockups.kit as kit;
using mockups.content as content;
using mockups.source as source;
using mockups.tracks as tracks;
using mockups.game as game;

// 1 Rail: one calm surface. A rail of icons picks the panel beside it, hairlines part the panels, and only what is
// selected or running has a colour.

const float Gutter = 16;       // from a panel's edge to its content
const float Bar = 40;          // every panel's header
const float Line = 28;         // a row of any list
const float SideWidth = 272, GameWidth = 640, RailWidth = 56;
const float Body = 14, Small = 13;

singleton RailParts { Entity page; Entity middle; Entity code; Entity right; Entity bottom; }

public void SetColours()
{
    static const uint theme[22] = {
        0x17181B, 0x121316, 0x212328, 0x26282E, 0x2E3138, 0x282B3D, 0x8290F8, 0xDADCE2, 0x9A9EAA, 0xFFFFFF, 0x8290F8,
        0x33363E, 0x5FC992, 0xE5B567, 0xF07A7A, 0x0E0F11, 0x121316, 0x26282D, 0x1C1D21, 0x7F8492, 0xF4F5F8, 0x22253A
    };
    static const uint syntax[7] = { 0xD0D3DB, 0x9AA5FF, 0x74C7C0, 0xE8CF9C, 0xE39A7B, 0x6B7080, 0x8E93A0 };
    static const uint rows[6] = { 0xA9ADBA, 0x737A92, 0xA9ADBA, 0x8290F8, 0x74C7C0, 0x5FC992 };
    kit.setTheme(theme);
    kit.setSyntax(syntax);
    kit.setTracks(rows);
}

/// The whole mock-up, part by part.
public void Build() { BuildTop(); BuildSide(); BuildCode(); BuildGame(); BuildInspector(); BuildBottom(); BuildStatus(); }

/// A panel's header, over a hairline.
Entity addBar(Entity parent)
{
    Entity bar = kit.row(parent, float2(0, Bar), float2(Gutter, 0), 8);
    kit.edge(bar, ui.Bottom);
    return bar;
}

void addTab(Entity bar, Characters name, bool selected)
{
    Entity tab = kit.row(bar, float2(0, Bar), float2(0, 0), 0);
    if (selected) kit.edge(tab, ui.Bottom, ThemeAccent, 2);
    kit.words(tab, name, Small, selected ? ThemeTextBright : ThemeTextDim, selected ? SansSemibold : Sans);
}

void addTool(Entity parent, icons.Shape shape, uint colour = ThemeTextDim) { kit.iconButton(parent, shape, float2(28, 28), 16, ThemeNone, colour, 6); }

void BuildTop()
{
    Entity page = kit.page(ui.Vertical, float2(0, 0), 0, ThemeSurface);
    RailParts.page = page;
    Entity top = kit.row(page, float2(0, 48), float2(0, 0), 0, ThemeInset);
    kit.edge(top, ui.Bottom);

    // Three parts, so that the transport is in the window's middle whatever the sides hold.
    Entity left = kit.row(top, float2(0, 48), float2(12, 0), 12);
    kit.grow(left);
    Entity mark = kit.row(left, float2(32, 32), float2(0, 0), 0, ThemePrimary, 8, 0.5, 0.5);
    kit.words(mark, "X", 18, ThemeBackdrop, SansBold);
    Entity project = kit.row(left, float2(0, 32), float2(8, 0), 6);
    kit.words(project, "Traversal", Body, ThemeTextBright, SansSemibold);
    icons.addIcon(project, icons.Shape::ChevronDown, 12, ThemeTextMuted);
    kit.words(left, "streams.xs", Body, ThemeTextDim);
    kit.dot(left, float2(6, 6), ThemeWarn);

    Entity run = kit.row(top, float2(0, 48), float2(0, 0), 4);
    addTool(run, icons.Shape::Restart);
    addTool(run, icons.Shape::StepBack);
    kit.iconButton(run, icons.Shape::Play, float2(44, 32), 16, ThemeButton, ThemeTextBright, 8);
    addTool(run, icons.Shape::StepForward);
    addTool(run, icons.Shape::Skip);
    kit.gap(run, 8, 0);
    kit.words(run, "Paused at 4.58 s", Small, ThemeText);
    kit.words(run, "·  frame 1,099", Small, ThemeTextMuted);

    Entity right = kit.row(top, float2(0, 48), float2(12, 0), 12, ThemeNone, 0, 0.5, 1);
    kit.grow(right);
    kit.words(right, "1.58 ms", Small, ThemeText);
    kit.meter(right, 0.379, float2(72, 32), 4, ThemeGood, ThemeButton);
    kit.words(right, "of 4.17", Small, ThemeTextMuted);
    kit.gap(right, 4, 0);
    addTool(right, icons.Shape::Undo);
    addTool(right, icons.Shape::Dots);
    kit.button(right, "Save", float2(72, 32), 0, Small, ThemePrimary, ThemeBackdrop, 8, SansSemibold);
}

void addRailIcon(Entity rail, icons.Shape shape, bool selected)
{
    kit.iconButton(rail, shape, float2(40, 40), 20, selected ? ThemeSelected : ThemeNone, selected ? ThemeAccent : ThemeTextMuted, 8);
}

void addListRow(Entity list, icons.Shape shape, Characters name, uint colour, Text end, bool selected)
{
    Entity item = kit.row(list, float2(0, Line), float2(8, 0), 8, selected ? ThemeSelectedRow : ThemeNone, 6);
    icons.addIcon(item, shape, 16, selected ? ThemeAccent : ThemeTextMuted);
    Entity label = kit.words(item, name, Body, colour);
    kit.grow(label);
    if (end.count != 0) cmd.SpawnChild(item, ui.Label, end, ui.Style(ThemeNone, ThemeTextMuted, 0));
    else if (selected) kit.dot(item, float2(6, 6), ThemeWarn);
}

void addHeading(Entity list, Characters name)
{
    Entity heading = kit.row(list, float2(0, 32), float2(8, 0), 0);
    kit.words(heading, name, 12, ThemeTextMuted, SansSemibold);
}

void BuildSide()
{
    Entity middle = kit.row(RailParts.page, float2(0, 0), float2(0, 0), 0, ThemeNone, 0, ui.Stretch);
    kit.grow(middle);
    RailParts.middle = middle;

    Entity rail = kit.column(middle, float2(RailWidth, 0), float2(8, 12), 4, ThemeInset, 0, 0.5);
    kit.edge(rail, ui.Right);
    addRailIcon(rail, icons.Shape::Folder, true);
    addRailIcon(rail, icons.Shape::Search, false);
    addRailIcon(rail, icons.Shape::Cube, false);
    addRailIcon(rail, icons.Shape::Picture, false);
    addRailIcon(rail, icons.Shape::Graph, false);
    addRailIcon(rail, icons.Shape::Gauge, false);
    kit.space(rail);
    addRailIcon(rail, icons.Shape::Book, false);
    addRailIcon(rail, icons.Shape::Contrast, false);

    Entity side = kit.column(middle, float2(SideWidth, 0), float2(0, 0), 0);
    kit.edge(side, ui.Right);
    Entity bar = addBar(side);
    Entity title = kit.words(bar, "Files", Small, ThemeTextBright, SansSemibold);
    kit.grow(title);
    addTool(bar, icons.Shape::Plus);
    addTool(bar, icons.Shape::Dots);

    Entity files = kit.column(side, float2(0, 0), float2(8, 8), 0);
    addHeading(files, "Traversal");
    for (uint i = 0; i < content.FileCount; i++)
        addListRow(files, icons.Shape::File, content.fileName(i), i == content.OpenFile ? ThemeTextBright : ThemeText, makeText("", Small), i == content.OpenFile);
    kit.gap(files, 0, 8);
    addHeading(files, "Packages it uses");
    for (uint i = 0; i < content.PackageCount; i++) addListRow(files, icons.Shape::Layers, content.packageName(i), ThemeTextDim, makeText("", Small), false);

    Entity world = addBar(side);
    kit.edge(world, ui.Top | ui.Bottom);
    Entity name = kit.words(world, "World", Small, ThemeTextBright, SansSemibold);
    kit.grow(name);
    kit.words(world, "1,284 entities", Small, ThemeTextMuted);
    Entity kinds = kit.column(side, float2(0, 0), float2(8, 8), 0);
    for (uint i = 0; i < content.KindCount; i++)
        addListRow(kinds, icons.Shape::Cube, content.kindName(i), i == 2 ? ThemeTextBright : ThemeText, makeText(content.kindTotal(i), Small), i == 2);
}

void BuildCode()
{
    Entity centre = kit.column(RailParts.middle, float2(0, 0), float2(0, 0), 0);
    kit.grow(centre);
    RailParts.code = centre;
    Entity body = kit.row(centre, float2(0, 0), float2(0, 0), 0, ThemeNone, 0, ui.Stretch);
    kit.grow(body);

    Entity code = kit.column(body, float2(0, 0), float2(0, 0), 0);
    kit.grow(code);
    kit.edge(code, ui.Right);
    Entity bar = addBar(code);
    cmd.Add(bar, ui.Stack(ui.Horizontal, 24, 0.5));
    addTab(bar, "streams.xs", true);
    addTab(bar, "route.xs", false);
    addTab(bar, "frame.xs", false);
    kit.space(bar);
    Entity views = kit.row(bar, float2(0, 28), float2(2, 2), 2, ThemeInset, 7);
    kit.button(views, "Code", float2(52, 24), 0, Small, ThemeButton, ThemeTextBright, 5, SansSemibold);
    kit.button(views, "Graph", float2(52, 24), 0, Small, ThemeNone, ThemeTextDim, 5);
    kit.button(views, "SPIR-V", float2(56, 24), 0, Small, ThemeNone, ThemeTextDim, 5);

    Entity lines = kit.column(code, float2(0, 0), float2(0, 12), 0);
    source.codeLines(lines, 11, 44, Body, 20, 48, 33, ThemeRaised);

    Entity right = kit.column(body, float2(GameWidth, 0), float2(0, 0), 0);
    RailParts.right = right;
}

void BuildGame()
{
    Entity bar = addBar(RailParts.right);
    kit.words(bar, "Game", Small, ThemeTextBright, SansSemibold);
    kit.space(bar);
    addTool(bar, icons.Shape::Target);
    addTool(bar, icons.Shape::Gauge);
    addTool(bar, icons.Shape::Columns);
    addTool(bar, icons.Shape::Picture);
    kit.rule(bar, 1, 16, ThemeEdge);
    Entity fit = kit.row(bar, float2(0, 28), float2(8, 0), 6);
    kit.words(fit, "1080p, fit", Small, ThemeTextDim);
    icons.addIcon(fit, icons.Shape::ChevronDown, 12, ThemeTextMuted);
    addTool(bar, icons.Shape::Expand);
    game.addGame(RailParts.right, float2(GameWidth, 360), 0);
}

/// A name and a value in a box, on the inspector's two columns.
void addField(Entity list, Characters name, Characters value)
{
    Entity field = kit.row(list, float2(0, 28), float2(0, 0), 8);
    kit.wordsIn(field, name, 72, TextLeft, Small, ThemeTextDim);
    Entity box = kit.row(field, float2(0, 28), float2(8, 0), 0, ThemeInset, 6);
    kit.edge(box);
    kit.grow(box);
    kit.words(box, value, Small, ThemeText);
}

void BuildInspector()
{
    Entity bar = addBar(RailParts.right);
    kit.edge(bar, ui.Top | ui.Bottom);
    kit.words(bar, "StreamPath", Small, ThemeTextBright, SansSemibold);
    kit.words(bar, "#32771", Small, ThemeTextMuted);
    kit.space(bar);
    kit.button(bar, "Active", float2(56, 24), 0, 12, ThemeSelected, ThemeAccent, 6, SansSemibold);

    Entity groups = kit.row(RailParts.right, float2(0, 0), float2(Gutter, 16), 32, ThemeNone, 0, 0);
    Entity first = kit.column(groups, float2(0, 0), float2(0, 0), 8), second = kit.column(groups, float2(0, 0), float2(0, 0), 8);
    kit.grow(first);
    kit.grow(second);
    kit.words(first, "Stream", 12, ThemeTextMuted, SansSemibold);
    for (uint i = 0; i < 3; i++) addField(first, content.fieldName(i), content.fieldValue(i));
    kit.words(second, "Reach, DrawOrder", 12, ThemeTextMuted, SansSemibold);
    for (uint i = 3; i < 6; i++) addField(second, content.fieldName(i), content.fieldValue(i));

    Entity calls = kit.column(RailParts.right, float2(0, 0), float2(Gutter, 0), 0);
    Entity heading = kit.row(calls, float2(0, 24), float2(0, 0), 0, ThemeNone, 0, 0);
    Entity title = kit.words(heading, "Calls that run on it", 12, ThemeTextMuted, SansSemibold);
    kit.grow(title);
    kit.words(heading, "ms", 12, ThemeTextMuted);
    for (uint i = 2; i < 5; i++) {
        Entity call = kit.row(calls, float2(0, Line), float2(0, 0), 8);
        Entity name = kit.words(call, content.callName(i), Small, ThemeText);
        kit.grow(name);
        kit.meter(call, float(content.callCost(i)) / 20, float2(72, 0), 4, ThemeAccent, ThemeButton);
        cmd.SpawnChild(call, ui.Label, content.costText(content.callCost(i), Small, TextRight), ui.Style(ThemeNone, ThemeTextDim, 0), ui.Box(float2(40, 0)));
    }
}

void BuildBottom()
{
    Entity bottom = kit.column(RailParts.code, float2(0, 264), float2(0, 0), 0);
    kit.edge(bottom, ui.Top);
    Entity bar = addBar(bottom);
    kit.edge(bar, ui.Top | ui.Bottom);
    cmd.Add(bar, ui.Stack(ui.Horizontal, 24, 0.5));
    addTab(bar, "Timeline", true);
    addTab(bar, "Output", false);
    addTab(bar, "Data", false);
    addTab(bar, "Performance", false);
    kit.space(bar);
    Entity find = kit.row(bar, float2(320, 28), float2(8, 0), 8, ThemeInset, 6);
    kit.edge(find);
    icons.addIcon(find, icons.Shape::Search, 14, ThemeTextMuted);
    kit.words(find, "Stop when, such as Play.combo == 0", Small, ThemeTextMuted);

    Entity body = kit.row(bottom, float2(0, 0), float2(Gutter, 0), 0, ThemeNone, 0, ui.Stretch);
    Entity names = kit.column(body, float2(104, 0), float2(0, 0), 0), rows = kit.column(body, float2(0, 0), float2(0, 0), 0);
    kit.grow(rows);
    kit.gap(names, 0, 28);
    tracks.addRuler(rows, 28, 12, ThemeTextMuted);
    for (uint i = 0; i < content.TrackCount; i++) {
        float height = i == 3 ? 44 : 28;
        Entity name = kit.row(names, float2(0, height), float2(0, 0), 0);
        kit.words(name, content.trackName(i), Small, ThemeTextDim);
        tracks.addTrack(rows, i, height, 6, 3);
    }
}

void BuildStatus()
{
    Entity bar = kit.row(RailParts.page, float2(0, 28), float2(Gutter, 0), 16, ThemeInset);
    kit.edge(bar, ui.Top);
    Entity done = kit.row(bar, float2(0, 0), float2(0, 0), 6);
    icons.addIcon(done, icons.Shape::Check, 14, ThemeGood);
    kit.words(done, "Compiled in 0.4 s", 12, ThemeTextDim);
    Entity warnings = kit.row(bar, float2(0, 0), float2(0, 0), 6);
    icons.addIcon(warnings, icons.Shape::Warning, 14, ThemeWarn);
    kit.words(warnings, "2 warnings", 12, ThemeTextDim);
    kit.space(bar);
    kit.words(bar, "Line 34, column 26", 12, ThemeTextDim);
}
