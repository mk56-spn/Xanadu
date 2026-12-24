module ui.key_rows;
using ui.ui2d as ui;
using ui.theme;
using engine.actions as actions;
using engine.input as input;
using engine.text as text;

// The screen where a player chooses their keys: every action of the game (engine.actions) under its block's name, with its three binds as
// buttons. A click on one waits for the next key; two actions on the same key are marked and said. What is changed is kept.
//
//     cmd.SpawnChild(window, keys.KeyList);
//     void Frame() { ui.HandleInput(); keys.HandleInput(); …; ui.Layout(); }

/// The list of actions. It scrolls, so give it a height, or ui.Grow in a column that has one.
public prefab KeyList : ui.List { Filled; ui.Stack(ui.Vertical, 6); ui.Box(float2(0, 0), 4); }
/// The same for a narrow column that scrolls itself: as high as its rows, each name over its keys.
public prefab KeyTable : ui.Column { Filled(narrow: true); ui.Stack(ui.Vertical, 6); }
/// A line under the list: what to press now, or which actions share a key.
public prefab KeyNote : ui.Label { Note; ui.Box(float2(0, 28), 4); ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 15); }
/// A button that puts every key back as the game came.
public prefab ResetAllButton : ui.Button { ResetsAll; ui.Box(float2(150, 30), 8); }

/// The program whose actions the list has.
component Filled { uint made; bool narrow; }
component Part { uint made; }
component Bind { uint action; uint place; }
component Resets { uint action; }
tag ResetsAll;
tag Note;

prefab Heading : ui.Label { ui.Box(float2(0, 40)); ui.Style(ThemeNone, ThemeText, 0); }
prefab Line : ui.Row { ui.Stack(ui.Horizontal, 8, 0.5); ui.Box(float2(0, 34)); }
prefab Name : ui.Label { ui.Grow(1.3); ui.Box(float2(0, 30)); }
prefab NameAbove : ui.Label { ui.Box(float2(0, 22)); }
prefab BindButton : ui.Button { Bind; ui.Border; ui.Grow(0.6); ui.Box(float2(0, 30), 4); ui.ClipText; }
prefab ResetButton : ui.Button { Resets; ui.Box(float2(56, 30), 4); }

/// `eats` while a press belongs to the choice of a key, and is no click on a button.
singleton Choice { bool eats; bool chose; uint version; uint clashes; uint first; uint second; }

/// Handles the clicks and writes the keys. Call it after ui.HandleInput and before ui.Layout.
public void HandleInput()
{
    ClearOld();
    Fill();
    Eat();
    if (!Choice.eats) { ClickBind(); ClickReset(); ClickResetAll(); }
    if (Choice.version != actions.Table.version && Choice.chose) actions.Keep();
    CountClashes();
    MarkClashes();
    WriteBinds();
    ShowResets();
    WriteNote();
}

void ClearOld(Entity e, in Part p) { if (p.made != actions.Table.made) cmd.Delete(e); }

void Fill(Entity e, ref Filled f)
{
    if (f.made == actions.Table.made) return;
    f.made = actions.Table.made;
    uint last = 0xFFFFFFFF;
    for (uint i = 0; i < actions.Table.count; i++) {
        uint set = actions.Table.setOf[i];
        if (set != last) {
            text.Text heading = text.makeText("", 20);
            actions.addSetName(heading, set);
            cmd.SpawnChild(e, Heading, heading, Part(f.made));
            last = set;
        }
        text.Text name = text.makeText("", 16);
        actions.addName(name, i);
        if (f.narrow) cmd.SpawnChild(e, NameAbove, name, Part(f.made));
        Entity line = cmd.SpawnChild(e, Line, Part(f.made));
        if (!f.narrow) cmd.SpawnChild(line, Name, name);
        for (uint b = 0; b < 3; b++) cmd.SpawnChild(line, BindButton, Bind(i, b), ui.buttonText("", 15));
        cmd.SpawnChild(line, ResetButton, Resets(i), ui.buttonText(""));
    }
}

/// A key or click that was the choice isn't also a click on the button that has the focus or is under it.
void Eat()
{
    if (actions.Listening.on) Choice.eats = true;
    else if (Choice.eats && input.Pointer.held == 0 && input.Pointer.released == 0 && all(input.Keys.pressed == 0)) Choice.eats = false;
    if (Choice.version == 0) Choice.version = actions.Table.version;
}

void ClickBind(in Bind b, ui.Clicked[] clicks) { Choice.chose = true; actions.listen(b.action, b.place); }
void ClickReset(in Resets r, ui.Clicked[] clicks) { Choice.chose = true; actions.reset(r.action); }
void ClickResetAll(ResetsAll, ui.Clicked[] clicks) { Choice.chose = true; actions.resetAll(); }

void CountClashes() { Choice.version = actions.Table.version; Choice.clashes = 0; Choice.first = 0xFFFFFFFF; }
[Threads(actions.Table.count)] void MarkClashes(uint i)
{
    for (uint b = 0; b < 3; b++)
        if (actions.clash(i, b) != 0) { Choice.clashes++; InterlockedMin(Choice.first, i * 3 + b); }
}

void WriteBinds(Entity e, in Bind b, ref text.Text t, ref ui.Style style, ref ui.Border border)
{
    text.textClear(t);
    uint keys = actions.bindAt(b.action, b.place);
    bool chosen = actions.Listening.on && actions.Listening.action == b.action && actions.Listening.bind == b.place;
    bool clashes = actions.clash(b.action, b.place) != 0;
    if (chosen) text.textAdd(t, "…"); else if (keys != 0) actions.addKeys(t, keys);
    style.textColour = clashes && !chosen ? ThemeWarn : ThemeText;
    style.background = chosen ? ThemeSelected : ThemeButton;
    border.colour = chosen ? ThemeAccent : clashes ? ThemeWarn : ThemeHairline;
}

/// The place stays when there is nothing to reset, so the keys don't move.
void ShowResets(in Resets r, ref text.Text t, ref ui.Style style)
{
    bool changed = actions.isChanged(r.action);
    text.textClear(t);
    if (changed) text.textAdd(t, "Reset");
    style.background = changed ? ThemeButton : ThemeNone;
}

void WriteNote(ref text.Text t, ref ui.Style style, Note)
{
    text.textClear(t);
    style.textColour = !actions.Listening.on && Choice.clashes != 0 ? ThemeWarn : ThemeTextDim;
    if (actions.Listening.on) {
        text.textAdd(t, "Press the key for ");
        actions.addName(t, actions.Listening.action);
        text.textAdd(t, ". Esc leaves it as it was, Delete takes the key away.");
    }
    else if (Choice.clashes != 0) {
        uint action = Choice.first / 3, other = actions.clash(action, Choice.first % 3) - 1;
        actions.addName(t, action);
        text.textAdd(t, " and ");
        actions.addName(t, other);
        text.textAdd(t, " are both on ");
        actions.addKeys(t, actions.bindAt(action, Choice.first % 3));
        text.textAdd(t, ".");
    }
    else text.textAdd(t, "Click a key to change it.");
}
