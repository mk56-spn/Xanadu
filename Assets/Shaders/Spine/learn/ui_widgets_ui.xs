module learn.ui_widgets_ui;
use engine.rich.rich;
use ui.ui2d_click;
use ui.ui2d_table;
use ui.ui2d_grid;
use learn.ui_widgets_demo;

// The demo's status line. It reads the widgets' state lists and rewrites the status markup in its fixed richBytes
// slot, padded with spaces to a fixed length (the RichText's count never changes, so this system touches no component
// and no event); imported last so its slot writes stay after every widget's.

const uint WsUiStatusAt = 16384u;
const uint WsUiStatusRoom = 768u;

public const uint WsUiChosen = 11u;
public const uint WsUiDragIdx = 18u;
public const uint WsUiStatusEnt = 5u;

string WsStMenuHead = "[b][color=#ffd36b]Menu[/color][/b]  ";
string WsStMenuNone = "[color=#7d86ab]none chosen[/color]";
string WsStMenuChosen = "[color=#cfd6ff]chose item[/color] [b][color=mint]#";
string WsStClose = "[/color][/b]";
string WsStTableHead = "    [b][color=#ffd36b]Table[/color][/b]  ";
string WsStSort = "[color=#cfd6ff]sort[/color] ";
string WsStName = "Name";
string WsStScore = "Score";
string WsStSize = "Size";
string WsStTime = "Time";
string WsStUp = " ^";
string WsStDown = " v";
string WsStSelected = " [color=#cfd6ff]selected[/color] ";
string WsStFrom = "[color=#7d86ab] · visible from row[/color] ";
string WsStRowsOf = "[color=#7d86ab] of[/color] ";
string WsStGridHead = "    [b][color=#ffd36b]Grid[/color][/b]  ";
string WsStItems = " [color=#7d86ab]items, selected[/color] ";
string WsStDragHead = "  [color=#ffd36b]drag-start[/color] #";
string WsStNewline = "\n";
string WsStTableChosen = "[color=#7d86ab]  (Score sorted descending; range 49996..50002 minus Ctrl-toggle 49998)[/color]";
string WsStGridChosen = "[color=#7d86ab]  (scrolled to row 5)[/color]";

system ws_status once
{
    if (ws_state.s[WsUiStatusEnt] == 0u) return;
    uint* b = richBytes.slot(0u);
    uint at = WsUiStatusAt;
    uint n = 0u;

    // Menu
    for (uint k = 0u; k < WsStMenuHeadLength; k++) richPut(b, at + n++, richPacked(WsStMenuHead[k >> 2u], k));
    uint chosen = ws_state.s[WsUiChosen];
    if (chosen == 0u) {
        for (uint k = 0u; k < WsStMenuNoneLength; k++) richPut(b, at + n++, richPacked(WsStMenuNone[k >> 2u], k));
    } else {
        for (uint k = 0u; k < WsStMenuChosenLength; k++) richPut(b, at + n++, richPacked(WsStMenuChosen[k >> 2u], k));
        n += uiRichUint(b, at + n, chosen, 1u);
        for (uint k = 0u; k < WsStCloseLength; k++) richPut(b, at + n++, richPacked(WsStClose[k >> 2u], k));
    }

    // Table
    for (uint k = 0u; k < WsStTableHeadLength; k++) richPut(b, at + n++, richPacked(WsStTableHead[k >> 2u], k));
    Entity te = ws_state.tableRoot[0];
    uint rows = 0u, sortCol = 0u, sortAsc = 1u;
    float rowH = 32.0;
    float scroll = 0.0;
    if (has<TableRoot>(te)) {
        TableRoot tr = get<TableRoot>(te);
        rows = tr.rowCount; sortCol = tr.sortCol; sortAsc = tr.sortAsc; rowH = tr.rowHeight; scroll = tr.scroll;
    }
    for (uint k = 0u; k < WsStSortLength; k++) richPut(b, at + n++, richPacked(WsStSort[k >> 2u], k));
    if (sortCol == 0u) { for (uint k = 0u; k < WsStNameLength; k++) richPut(b, at + n++, richPacked(WsStName[k >> 2u], k)); }
    else if (sortCol == 1u) { for (uint k = 0u; k < WsStScoreLength; k++) richPut(b, at + n++, richPacked(WsStScore[k >> 2u], k)); }
    else if (sortCol == 2u) { for (uint k = 0u; k < WsStSizeLength; k++) richPut(b, at + n++, richPacked(WsStSize[k >> 2u], k)); }
    else { for (uint k = 0u; k < WsStTimeLength; k++) richPut(b, at + n++, richPacked(WsStTime[k >> 2u], k)); }
    if (sortAsc != 0u) { for (uint k = 0u; k < WsStUpLength; k++) richPut(b, at + n++, richPacked(WsStUp[k >> 2u], k)); }
    else { for (uint k = 0u; k < WsStDownLength; k++) richPut(b, at + n++, richPacked(WsStDown[k >> 2u], k)); }
    for (uint k = 0u; k < WsStSelectedLength; k++) richPut(b, at + n++, richPacked(WsStSelected[k >> 2u], k));
    n += uiRichUint(b, at + n, ui2dTableSelected(), 1u);
    for (uint k = 0u; k < WsStFromLength; k++) richPut(b, at + n++, richPacked(WsStFrom[k >> 2u], k));
    uint first = uint(max(0.0, round(scroll / max(rowH, 1.0))));
    n += uiRichUint(b, at + n, min(first, rows), 1u);
    for (uint k = 0u; k < WsStRowsOfLength; k++) richPut(b, at + n++, richPacked(WsStRowsOf[k >> 2u], k));
    n += uiRichUint(b, at + n, rows, 1u);

    // Grid
    for (uint k = 0u; k < WsStGridHeadLength; k++) richPut(b, at + n++, richPacked(WsStGridHead[k >> 2u], k));
    Entity ge = ws_state.gridRoot[0];
    uint items = 0u;
    if (has<GridRoot>(ge)) items = get<GridRoot>(ge).itemCount;
    n += uiRichUint(b, at + n, items, 1u);
    for (uint k = 0u; k < WsStItemsLength; k++) richPut(b, at + n++, richPacked(WsStItems[k >> 2u], k));
    n += uiRichUint(b, at + n, ui2dGridSelected(), 1u);
    if (ws_state.s[WsUiDragIdx] != 0u) {
        for (uint k = 0u; k < WsStDragHeadLength; k++) richPut(b, at + n++, richPacked(WsStDragHead[k >> 2u], k));
        n += uiRichUint(b, at + n, ws_state.s[WsUiDragIdx], 1u);
    }
    for (uint k = 0u; k < WsStNewlineLength; k++) richPut(b, at + n++, richPacked(WsStNewline[k >> 2u], k));
    for (uint k = 0u; k < WsStTableChosenLength; k++) richPut(b, at + n++, richPacked(WsStTableChosen[k >> 2u], k));
    for (uint k = 0u; k < WsStGridChosenLength; k++) richPut(b, at + n++, richPacked(WsStGridChosen[k >> 2u], k));
    if (n < WsUiStatusRoom)
        for (uint k = n; k < WsUiStatusRoom; k++) richPut(b, at + k, 32u);
}
