module learn.ui_widgets_events;
use ui.ui2d_click;
use ui.ui2d_menu;
use ui.ui2d_table;
use ui.ui2d_grid;
use learn.ui_widgets_demo;

// The demo's event-to-status records: the four typed events the widgets raise land in ws_state.s. Imported after the
// widget modules (and the demo) so every consumer is author-after its emitters in any module order.

system ws_on_menu each event c of MenuChosen
{
    ws_state.s[WsChosen] = c.value;
}

system ws_on_table each event t of TableSelect
{
    ws_state.s[WsTableSelKind] = t.kind;
    ws_state.s[WsTableSelCount] = t.count;
    ws_state.s[WsTableSelIdx] = t.index;
}

system ws_on_grid each event g of GridSelect
{
    ws_state.s[WsGridSelKind] = g.kind;
    ws_state.s[WsGridSelCount] = g.count;
    ws_state.s[WsGridSelIdx] = g.index;
}

system ws_on_drag each event d of GridDragStart
{
    ws_state.s[WsDragIdx] = d.index + 1u;
}

