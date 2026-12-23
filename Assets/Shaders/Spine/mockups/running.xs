module mockups.running;
using engine.text;
using ui.ui2d as ui;
using ui.icons as icons;
using ui.theme;
using mockups.kit as kit;
using mockups.content as content;
using mockups.source as source;
using mockups.tracks as tracks;
using mockups.game as game;

// 5 Running order: you move through the game, not its files. The calls of one frame, in the order they run and with what
// each costs, are the way around; the middle is about the call you pick, and the right is what it did.

const float Margin = 24, Gap = 16;                             // round the window, and between cards
const float Pad = 20, Round = 14;                              // inside a card, and its corners
const float ListWidth = 376, GameWidth = 560;
const float Body = 14, Small = 13;

singleton OrderParts { Entity page; Entity list; Entity centre; Entity right; }

public void SetColours()
{
    static const uint theme[22] = {
        0xFFFFFF, 0xF3F5F9, 0xEBEEF4, 0xE3E7EF, 0xD9DEE8, 0xEEEDFD, 0x5046E5, 0x2A3142, 0x5D677B, 0xFFFFFF, 0x5046E5,
        0xCBD2DE, 0x1F9D6B, 0xC97A10, 0xD6455D, 0xE7EBF2, 0xE9EDF4, 0xE2E6EE, 0xF8F9FC, 0x6E788B, 0x141926, 0xEEEDFD
    };
    static const uint syntax[7] = { 0x2A3142, 0x5046E5, 0x0E7C86, 0x9A4B00, 0xB0305C, 0x7F899C, 0x5D677B };
    static const uint rows[6] = { 0x5D677B, 0xA9B2C3, 0x7F899C, 0x5046E5, 0x18A3A8, 0x1F9D6B };
    kit.setTheme(theme);
    kit.setSyntax(syntax);
    kit.setTracks(rows);
}

public void Build() { BuildTop(); BuildOrder(); BuildCall(); BuildEntities(); BuildGame(); BuildRecording(); BuildSelected(); }

void lift(Entity card) { kit.edge(card); kit.shadow(card, 16, 3, 0.06); }

void BuildTop()
{
    Entity page = kit.page(ui.Vertical, float2(Margin, 16), Gap, ThemeBackdrop);
    OrderParts.page = page;
    Entity top = kit.row(page, float2(0, 48), float2(0, 0), 0);
    Entity left = kit.row(top, float2(0, 48), float2(0, 0), 12);
    kit.grow(left);
    Entity mark = kit.row(left, float2(40, 40), float2(0, 0), 0, ThemePrimary, 12, 0.5, 0.5);
    kit.words(mark, "X", 20, ThemeTextSelected, SansBold);
    kit.words(left, "Traversal", 20, ThemeTextBright, SansSemibold);
    icons.addIcon(left, icons.Shape::ChevronDown, 14, ThemeTextDim);

    Entity search = kit.row(top, float2(520, 44), float2(16, 0), 12, ThemeSurface, 12);
    lift(search);
    icons.addIcon(search, icons.Shape::Search, 16, ThemeTextDim);
    Entity hint = kit.words(search, "Go to a call, a file or an entity", Body, ThemeTextMuted);
    kit.grow(hint);
    kit.button(search, "Ctrl K", float2(0, 24), 8, 12, ThemeButton, ThemeTextDim, 6);

    Entity right = kit.row(top, float2(0, 48), float2(0, 0), 8, ThemeNone, 0, 0.5, 1);
    kit.grow(right);
    Entity done = kit.row(right, float2(0, 0), float2(0, 0), 6);
    icons.addIcon(done, icons.Shape::Check, 16, ThemeGood);
    kit.words(done, "Compiled", Body, ThemeTextDim);
    kit.gap(right, 8, 0);
    kit.iconButton(right, icons.Shape::Book, float2(40, 40), 18, ThemeNone, ThemeTextDim, 12);
    kit.iconButton(right, icons.Shape::Undo, float2(40, 40), 18, ThemeNone, ThemeTextDim, 12);
    kit.button(right, "Save", float2(88, 40), 0, Body, ThemePrimary, ThemeTextSelected, 12, SansSemibold);

    Entity main = kit.row(page, float2(0, 0), float2(0, 0), Gap, ThemeNone, 0, ui.Stretch);
    kit.grow(main);
    Entity list = kit.column(main, float2(ListWidth, 0), float2(0, 0), 0, ThemeSurface, Round);
    lift(list);
    OrderParts.list = list;
    Entity centre = kit.column(main, float2(0, 0), float2(0, 0), Gap);
    kit.grow(centre);
    OrderParts.centre = centre;
    OrderParts.right = kit.column(main, float2(GameWidth, 0), float2(0, 0), Gap);
}

void addPhase(Entity list, Characters name, uint cost)
{
    Entity head = kit.row(list, float2(0, 32), float2(12, 0), 0, ThemeNone, 0, 0.5);
    Entity label = kit.words(head, name, Small, ThemeTextDim, SansSemibold);
    kit.grow(label);
    cmd.SpawnChild(head, ui.Label, content.costText(cost, Small, TextRight), ui.Style(ThemeNone, ThemeTextMuted, 0));
}

void BuildOrder()
{
    Entity head = kit.column(OrderParts.list, float2(0, 0), float2(Pad, Pad), 12);
    Entity title = kit.row(head, float2(0, 0), float2(0, 0), 0, ThemeNone, 0, 1);
    Entity name = kit.words(title, "One frame", 20, ThemeTextBright, SansSemibold);
    kit.grow(name);
    kit.words(title, "1.58 of 4.17 ms", Body, ThemeTextDim);
    // The frame's time, a piece for each phase, and what is left of the budget.
    Entity budget = kit.row(head, float2(0, 8), float2(0, 0), 2, ThemeNone, 0, ui.Stretch);
    Entity read = kit.row(budget, float2(0, 8), float2(0, 0), 0, ThemeWarn, 4);
    kit.grow(read, 5);
    Entity update = kit.row(budget, float2(0, 8), float2(0, 0), 0, ThemeAccent, 4);
    kit.grow(update, 39);
    Entity draw = kit.row(budget, float2(0, 8), float2(0, 0), 0, ThemeGood, 4);
    kit.grow(draw, 117);
    Entity rest = kit.row(budget, float2(0, 8), float2(0, 0), 0, ThemeButton, 4);
    kit.grow(rest, 256);

    Entity list = kit.column(OrderParts.list, float2(0, 0), float2(8, 0), 0);
    kit.grow(list);
    for (uint i = 0; i < content.CallCount; i++) {
        if (i == 0) addPhase(list, "Read", 2);
        if (i == content.FirstUpdate) { kit.gap(list, 0, 12); addPhase(list, "Update", 39); }
        if (i == content.FirstDraw) { kit.gap(list, 0, 12); addPhase(list, "Draw", 117); }
        bool selected = i == content.SelectedCall;
        Entity call = kit.row(list, float2(0, 58), float2(12, 0), 14, selected ? ThemeSelectedRow : ThemeNone, 10);
        Entity number = kit.row(call, float2(28, 28), float2(0, 0), 0, selected ? ThemePrimary : ThemeButton, 14, 0.5, 0.5);
        cmd.SpawnChild(number, ui.Label, content.numberText(i + 1, Small, TextCentre, SansSemibold), ui.Style(ThemeNone, selected ? ThemeTextSelected : ThemeTextDim, 0));
        Entity text = kit.column(call, float2(0, 0), float2(0, 0), 0);
        kit.grow(text);
        kit.words(text, content.callName(i), 15, ThemeTextBright, SansSemibold);
        kit.words(text, content.callFile(i), Small, ThemeTextDim);
        kit.meter(call, float(content.callCost(i)) / 74, float2(64, 0), 6, i < content.FirstUpdate ? ThemeWarn : i < content.FirstDraw ? ThemeAccent : ThemeGood, selected ? ThemePressed : ThemeButton);
        cmd.SpawnChild(call, ui.Label, content.costText(content.callCost(i), Body, TextRight), ui.Style(ThemeNone, ThemeText, 0), ui.Box(float2(32, 0)));
    }
    Entity foot = kit.row(OrderParts.list, float2(0, 52), float2(Pad, 0), 8);
    kit.edge(foot, ui.Top);
    icons.addIcon(foot, icons.Shape::Folder, 16, ThemeTextDim);
    Entity files = kit.words(foot, "11 files, 3 packages", Body, ThemeText);
    kit.grow(files);
    icons.addIcon(foot, icons.Shape::ChevronRight, 14, ThemeTextMuted);
}

/// What a call does to a component: a word, then the names in soft boxes.
void addChip(Entity row, Characters name, uint background, uint colour)
{
    kit.button(row, name, float2(0, 26), 10, Small, background, colour, 8, SansSemibold);
}

void BuildCall()
{
    Entity card = kit.column(OrderParts.centre, float2(0, 0), float2(0, 0), 0, ThemeSurface, Round);
    lift(card);
    kit.grow(card);
    Entity head = kit.column(card, float2(0, 0), float2(24, Pad), 12);
    kit.edge(head, ui.Bottom);
    Entity title = kit.row(head, float2(0, 0), float2(0, 0), 12);
    Entity names = kit.column(title, float2(0, 0), float2(0, 0), 0);
    kit.grow(names);
    kit.words(names, "HoldStreams", 28, ThemeTextBright, SansSemibold);
    kit.words(names, "Locks an arm onto a head in range, and stretches it.", 15, ThemeTextDim);
    Entity views = kit.row(title, float2(0, 36), float2(3, 3), 2, ThemeButton, 10);
    kit.button(views, "Code", float2(64, 30), 0, Body, ThemeSurface, ThemeTextBright, 8, SansSemibold);
    kit.button(views, "Graph", float2(64, 30), 0, Body, ThemeNone, ThemeTextDim, 8);
    kit.button(views, "SPIR-V", float2(64, 30), 0, Body, ThemeNone, ThemeTextDim, 8);
    Entity uses = kit.row(head, float2(0, 0), float2(0, 0), 8);
    kit.words(uses, "Reads", Small, ThemeTextDim);
    addChip(uses, "Stream", ThemeButton, ThemeText);
    addChip(uses, "Character", ThemeButton, ThemeText);
    kit.gap(uses, 8, 0);
    kit.words(uses, "Writes", Small, ThemeTextDim);
    addChip(uses, "Reach", ThemeSelected, ThemeAccent);
    kit.gap(uses, 8, 0);
    kit.words(uses, "Sends", Small, ThemeTextDim);
    addChip(uses, "Locked", ThemeSelected, ThemeAccent);

    Entity lines = kit.column(card, float2(0, 0), float2(0, 16), 0);
    kit.grow(lines);
    source.codeLines(lines, 17, 43, Body, 21, 48, 33, ThemeSelected, 25, 37);

    Entity foot = kit.row(card, float2(0, 44), float2(24, 0), 8);
    kit.edge(foot, ui.Top);
    icons.addIcon(foot, icons.Shape::Warning, 16, ThemeWarn);
    Entity warning = kit.words(foot, "Line 29 reads last frame's Character. MoveCharacter runs later.", Body, ThemeText);
    kit.grow(warning);
    kit.words(foot, "streams.xs, line 34", Small, ThemeTextMuted);
}

void BuildEntities()
{
    Entity card = kit.column(OrderParts.centre, float2(0, 0), float2(0, 0), 0, ThemeSurface, Round);
    lift(card);
    Entity head = kit.row(card, float2(0, 48), float2(24, 0), 0);
    Entity title = kit.words(head, "It ran on 3 of 6 StreamPaths", 16, ThemeTextBright, SansSemibold);
    kit.grow(title);
    kit.words(head, "All 1,284 entities", Body, ThemeAccent, SansSemibold);
    for (uint i = 0; i < 3; i++) {
        bool selected = i == 1;
        Entity line = kit.row(card, float2(0, 40), float2(24, 0), 24, selected ? ThemeSelectedRow : ThemeNone);
        kit.edge(line, ui.Top);
        Text name = makeText("#", Body, TextLeft, selected ? SansSemibold : Sans);
        textAdd(name, 32770 + i);
        cmd.SpawnChild(line, ui.Label, name, ui.Style(ThemeNone, selected ? ThemeAccent : ThemeText, 0), ui.Box(float2(96, 0)));
        Text beat = makeText("beat ", Body);
        textAdd(beat, 11 + i);
        cmd.SpawnChild(line, ui.Label, beat, ui.Style(ThemeNone, ThemeText, 0), ui.Box(float2(96, 0)));
        Text arm = makeText("arm ", Body);
        textAdd(arm, i == 0 ? 0 : 3 - i);
        cmd.SpawnChild(line, ui.Label, arm, ui.Style(ThemeNone, ThemeText, 0), ui.Box(float2(96, 0)));
        kit.words(line, i == 0 ? "head 96, –302" : i == 1 ? "head 412, –87" : "head 300, 84", Body, ThemeText);
        kit.space(line);
        kit.words(line, "stretch", Body, ThemeTextDim);
        kit.meter(line, i == 0 ? 0.62 : i == 1 ? 0.18 : 0.05, float2(144, 0), 6, ThemeAccent, selected ? ThemePressed : ThemeButton);
        cmd.SpawnChild(line, ui.Label, content.costText(i == 0 ? 62 : i == 1 ? 18 : 5, Body, TextRight), ui.Style(ThemeNone, ThemeText, 0), ui.Box(float2(32, 0)));
    }
    kit.gap(card, 0, 8);
}

void BuildGame()
{
    Entity card = kit.column(OrderParts.right, float2(0, 0), float2(0, 0), 0, ThemeSurface, Round);
    lift(card);
    Entity inner = kit.column(card, float2(0, 0), float2(8, 8), 0);
    game.addGame(inner, float2(GameWidth - 16, 306), 8);
    Entity bar = kit.row(card, float2(0, 56), float2(Pad, 0), 8, ThemeNone, 0, 0);
    kit.iconButton(bar, icons.Shape::Play, float2(44, 44), 18, ThemePrimary, ThemeTextSelected, 22, 2);
    kit.iconButton(bar, icons.Shape::StepBack, float2(36, 44), 18, ThemeNone, ThemeText, 10);
    kit.iconButton(bar, icons.Shape::StepForward, float2(36, 44), 18, ThemeNone, ThemeText, 10);
    kit.iconButton(bar, icons.Shape::Restart, float2(36, 44), 18, ThemeNone, ThemeText, 10);
    kit.space(bar);
    Entity when = kit.column(bar, float2(0, 44), float2(0, 0), 0, ThemeNone, 0, 1, 0.5);
    kit.words(when, "4.58 s", 16, ThemeTextBright, SansSemibold);
    kit.words(when, "frame 1,099", Small, ThemeTextDim);
}

void BuildRecording()
{
    Entity card = kit.column(OrderParts.right, float2(0, 0), float2(Pad, 12), 0, ThemeSurface, Round);
    lift(card);
    Entity head = kit.row(card, float2(0, 32), float2(0, 0), 0);
    Entity title = kit.words(head, "Recording", 16, ThemeTextBright, SansSemibold);
    kit.grow(title);
    kit.words(head, "Stop when", Body, ThemeAccent, SansSemibold);
    kit.gap(card, 0, 4);
    Entity body = kit.row(card, float2(0, 0), float2(0, 0), 0, ThemeNone, 0, ui.Stretch);
    Entity names = kit.column(body, float2(88, 0), float2(0, 0), 0), rows = kit.column(body, float2(0, 0), float2(0, 0), 0);
    kit.grow(rows);
    kit.gap(names, 0, 24);
    tracks.addRuler(rows, 24, 12, ThemeTextMuted);
    for (uint i = 0; i < content.TrackCount; i++) {
        float height = i == 3 ? 52 : 28;
        Entity name = kit.row(names, float2(0, height), float2(0, 0), 0);
        kit.words(name, content.trackName(i), Small, ThemeTextDim);
        tracks.addTrack(rows, i, height, 5, 3);
    }
}

void BuildSelected()
{
    Entity card = kit.column(OrderParts.right, float2(0, 0), float2(Pad, 12), 0, ThemeSurface, Round);
    lift(card);
    kit.grow(card);
    Entity head = kit.row(card, float2(0, 32), float2(0, 0), 8);
    kit.words(head, "StreamPath", 16, ThemeTextBright, SansSemibold);
    Entity number = kit.words(head, "#32771", Body, ThemeTextMuted);
    kit.grow(number);
    addChip(head, "Active", ThemeSelected, ThemeAccent);
    kit.gap(card, 0, 8);
    Entity both = kit.row(card, float2(0, 0), float2(0, 0), 24, ThemeNone, 0, 0);
    Entity left = kit.column(both, float2(0, 0), float2(0, 0), 8), right = kit.column(both, float2(0, 0), float2(0, 0), 8);
    kit.grow(left);
    kit.grow(right);
    for (uint i = 0; i < content.FieldCount; i++) {
        Entity field = kit.row(i < 3 ? left : right, float2(0, 36), float2(0, 0), 8);
        kit.wordsIn(field, content.fieldName(i), 64, TextLeft, Body, ThemeTextDim);
        Entity box = kit.row(field, float2(0, 36), float2(12, 0), 0, ThemeInset, 10);
        kit.grow(box);
        kit.words(box, content.fieldValue(i), Body, ThemeText);
    }
    kit.gap(card, 0, 16);
    Entity uses = kit.row(card, float2(0, 40), float2(0, 0), 8, ThemeNone, 0, 1);
    kit.edge(uses, ui.Top);
    Entity label = kit.row(uses, float2(56, 26), float2(0, 0), 0);
    kit.words(label, "Used by", Body, ThemeTextDim);
    addChip(uses, "StartStreams", ThemeButton, ThemeText);
    addChip(uses, "HoldStreams", ThemeSelected, ThemeAccent);
    addChip(uses, "MoveNotes", ThemeButton, ThemeText);
}
