module mockups.wide;
using engine.text;
using ui.ui2d as ui;
using ui.icons as icons;
using ui.theme;
using mockups.kit as kit;
using mockups.content as content;
using mockups.source as source;
using mockups.game as game;
using mockups.folio as folio;

// Folio with a large game: the same page, for watching while you write. The game takes seven of the twelve columns and the
// source five. The lists of files and of the world fold away behind the file's name, and what is about the game stays under it.

const float SourceWidth = 728, GameWidth = 1032, Gutter = 32;
const float Body = 15, Small = 13;
const uint FirstLine = 17, LastLine = 43, CaretLine = 33, NoteLine = 28;

singleton WideParts { Entity source; Entity game; }

public void Build() { BuildColumns(); BuildSource(); BuildGame(); BuildDetails(); folio.BuildTimeline(); }

void BuildColumns()
{
    Entity main = folio.addPage();
    WideParts.source = kit.column(main, float2(SourceWidth, 0), float2(0, 32), 0);
    WideParts.game = kit.column(main, float2(GameWidth, 0), float2(0, 32), 0);
}

void BuildSource()
{
    Entity head = kit.row(WideParts.source, float2(0, 0), float2(0, 0), 24, ThemeNone, 0, 1);
    Entity title = kit.column(head, float2(0, 0), float2(0, 0), 0);
    kit.grow(title);
    Entity name = kit.row(title, float2(0, 0), float2(0, 0), 14);
    kit.words(name, "streams.xs", 48, ThemeTextBright, SansLight);
    icons.addIcon(name, icons.Shape::ChevronDown, 18, ThemeTextDim);
    kit.words(title, "51 lines, changed 2 minutes ago. Compiled in 0.4 s.", Body, ThemeTextDim);
    kit.words(head, "Code", Body, ThemeTextBright, SansSemibold);
    kit.words(head, "Graph", Body, ThemeTextDim);
    kit.words(head, "SPIR-V", Body, ThemeTextDim);
    kit.gap(WideParts.source, 0, 24);

    Entity body = kit.row(WideParts.source, float2(0, 0), float2(0, 0), 0, ThemeNone, 0, 0);
    Entity lines = kit.column(body, float2(560, 0), float2(0, 0), 0);
    source.codeLines(lines, FirstLine, LastLine, 14, 22, 24, CaretLine, ThemeInset);
    Entity notes = kit.column(body, float2(168, 0), float2(16, 0), 2);
    kit.gap(notes, 0, float(NoteLine - FirstLine) * 22 - 2);
    kit.words(notes, "Line 29", Small, ThemeWarn, SansSemibold);
    kit.words(notes, "Character.position", 14, ThemeText);
    kit.words(notes, "is still the last", 14, ThemeText);
    kit.words(notes, "frame's: it moves", 14, ThemeText);
    kit.words(notes, "after this call.", 14, ThemeText);
}

void BuildGame()
{
    game.addGame(WideParts.game, float2(GameWidth, 580), 0);
    Entity caption = kit.row(WideParts.game, float2(0, 52), float2(0, 0), 16);
    kit.words(caption, "Frame 1,099, at 4.58 seconds", Body, ThemeText);
    kit.space(caption);
    kit.words(caption, "Stop when", Body, ThemeTextDim);
    Entity condition = kit.row(caption, float2(150, 28), float2(0, 0), 0);
    kit.edge(condition, ui.Bottom);
    kit.words(condition, "Play.combo == 0", Body, ThemeTextMuted);
    kit.gap(caption, 16, 0);
    icons.addIcon(caption, icons.Shape::Restart, 18, ThemeText);
    icons.addIcon(caption, icons.Shape::StepBack, 18, ThemeText);
    kit.iconButton(caption, icons.Shape::Play, float2(36, 36), 16, ThemePrimary, ThemeSurface, 18);
    icons.addIcon(caption, icons.Shape::StepForward, 18, ThemeText);
    icons.addIcon(caption, icons.Shape::Expand, 18, ThemeText);
}

/// A heading over two columns of three lines each. Returns the columns' row.
Entity addList(Entity parent, Characters name, Characters end)
{
    Entity list = kit.column(parent, float2(0, 0), float2(0, 0), 0);
    kit.grow(list);
    folio.addHeading(list, name, end);
    return kit.row(list, float2(0, 0), float2(0, 0), Gutter, ThemeNone, 0, 0);
}

Entity addHalf(Entity list)
{
    Entity half_ = kit.column(list, float2(0, 0), float2(0, 0), 0);
    kit.grow(half_);
    return half_;
}

void addCall(Entity parent, uint call) { folio.addEntry(parent, content.callName(call), content.costText(content.callCost(call), Body, TextRight), call == content.SelectedCall, true); }

void BuildDetails()
{
    Entity both = kit.row(WideParts.game, float2(0, 0), float2(0, 0), Gutter, ThemeNone, 0, 0);
    Entity fields = addList(both, "StreamPath", "#32771"), first = addHalf(fields), second = addHalf(fields);
    for (uint i = 0; i < content.FieldCount; i++)
        folio.addEntry(i < 3 ? first : second, content.fieldName(i), makeText(content.fieldValue(i), Body, TextRight), false, true);
    Entity calls = addList(both, "This frame", "1.58 of 4.17 ms"), left = addHalf(calls), right = addHalf(calls);
    addCall(left, 8);
    addCall(left, 9);
    addCall(left, 10);
    addCall(right, 4);
    addCall(right, 3);
    folio.addEntry(right, "Six more", content.costText(21, Body, TextRight), false, true);
}
