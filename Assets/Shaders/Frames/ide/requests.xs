module ide.requests;
using engine.input;
using ui.ui2d as ui;
using ui.menu as menu;
using ui.dock as dock;
using ide.events;
using ide.components;
using ide.singletons;
using ide.game_state;

// What the IDE's world asks the host to do (Docs/engine.md §1.4), in one numbered list: a click on a widget with Asks, a
// menu's choice (its value is the verb), a shortcut, and the host's own asks (`ideCommands`: the palette, CPU UI not moved
// yet, a script) all become Request events, which Send numbers into `ideRequests`. The host carries out each number once
// (IdeRequestSystem). A request the game can't take as it stands (game_state.can) is dropped here, whoever asked.
// ShowPanel isn't the game's: the world brings that panel's tab forward (ide.layout).
//
// To add a shortcut, add a row to `shortcut` and count it in Shortcuts.

/// The last 16 requests: (number from 1, verb, pointer buttons, with).
outbox uint4 ideRequests[16];
/// The host's asks, the newest 16: (number from 1, verb, buttons, with).
inbox uint4 ideCommands[16];
/// (the newest of the host's asks heard, 1 while the world holds the pointer wherever it goes, 1 while it has the keys, 0).
outbox uint4 ideAck[1];

/// The modifiers a shortcut wants held, exactly.
const uint ModCtrl = 1, ModShift = 2, ModAlt = 4;

/// The shortcuts, (key, modifiers, verb, focus): F8 pause or play, Shift+F8 back a second, F10 step, Shift+F10 back a frame,
/// wherever the keys are; and, while no text has the keys, the world's edits: Ctrl+Z undo, Ctrl+Shift+Z or Ctrl+Y redo,
/// Delete and Ctrl+D the entity INSPECT picked.
const uint Shortcuts = 9;
uint4 shortcut(uint i)
{
    uint4 rows[9] = {
        uint4(KeyF1 + 7, 0, Toggle, FocusAny), uint4(KeyF1 + 7, ModShift, BackSecond, FocusAny),
        uint4(KeyF1 + 9, 0, Step, FocusAny), uint4(KeyF1 + 9, ModShift, BackFrame, FocusAny),
        uint4(KeyZ, ModCtrl, Undo, FocusNone | FocusGame), uint4(KeyZ, ModCtrl | ModShift, Redo, FocusNone | FocusGame),
        uint4(KeyY, ModCtrl, Redo, FocusNone | FocusGame), uint4(KeyDelete, 0, DeleteEntity, FocusNone | FocusGame),
        uint4(KeyD, ModCtrl, Duplicate, FocusNone | FocusGame) };
    return rows[min(i, Shortcuts - 1)];
}

/// This frame's clicks, menu choices, shortcuts and host asks are Request events.
public void Hear() { RequestClicked(); RequestChosen(); RequestShortcuts(); HearHost(); }

/// This frame's requests are in ideRequests, and ideAck says what was heard and who holds the pointer and the keys.
public void Send() { NumberRequests(); Acknowledge(); }

void RequestClicked(in Asks a, ui.Clicked[] clicks)
{
    if ((clicks[0].buttons & 1) != 0 && can(a.verb)) cmd.Emit(Request(a.verb, clicks[0].buttons, asuint(a.with)));
}

void RequestChosen()
{
    uint verb = menu.MenuState.value;
    if (verb != 0 && !has<OwnMenu>(menu.MenuState.menu) && can(verb)) cmd.Emit(Request(verb, 1, 0));
}

void RequestShortcuts()
{
    uint mods = (keyHeld(KeyLeftCtrl) || keyHeld(KeyRightCtrl) ? ModCtrl : 0) | (keyHeld(KeyLeftShift) || keyHeld(KeyRightShift) ? ModShift : 0)
        | (keyHeld(KeyLeftAlt) || keyHeld(KeyRightAlt) ? ModAlt : 0);
    uint focus = ui.Focus.typing != 0 ? FocusText : game().focus;
    for (uint i = 0; i < Shortcuts; i++) {
        uint4 row = shortcut(i);
        if (keyPressed(row.x) && mods == row.y && (row.w & focus) != 0 && can(row.z)) cmd.Emit(Request(row.z, 1, 0));
    }
}

/// The host's asks, each once, in its order. ShowPanel is kept for ide.layout; the rest are requests.
void HearHost()
{
    for (uint i = 0; i < min(ideCommands.count, 16); i++) {
        uint4 ask = ideCommands[i];
        if (ask.x <= RequestState.heard) continue;
        RequestState.heard = ask.x;
        if (ask.y == ShowPanel) RequestState.panelAsked = uint(asfloat(ask.w)) + 1;
        else if (can(ask.y)) cmd.Emit(Request(ask.y, ask.z, ask.w));
    }
}

void NumberRequests(Request request)
{
    uint n = RequestState.count++;
    ideRequests[n % 16] = uint4(n + 1, request.verb, request.buttons, request.with);
}

void Acknowledge()
{
    bool holds = ui.PointerState.active != ENTITY_NONE || ui.PopupState.count != 0 || dock.DockDrag.header != ENTITY_NONE
        || (game().flags & GamePicking) != 0;
    ideAck[0] = uint4(RequestState.heard, holds ? 1 : 0, ui.Focus.typing, 0);
}
