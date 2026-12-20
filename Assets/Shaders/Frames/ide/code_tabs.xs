module ide.code_tabs;
using ui.ui2d as ui;
using engine.text as text;
using ide.events;
using ide.code_components;
using ide.code_prefabs;
using ide.code_singletons;
using ide.code_words;

// The code's tabs (Docs/engine.md §2): over each view of the code, a strip of its open texts. The host sends each
// view's strip and tabs every frame (`ideCodeStrips`, `ideCodeTabs`). The world decides what shows: a view only while
// the host has it, a tab's cross only beside another tab, the strip only while it holds two tabs or its view stands
// alone (then SPLIT, while there is room). It decides which tab looks picked, and what a press asks: ShowTab, CloseTab,
// Split or CloseView, which the host carries out on its texts.

/// A view's strip, five rows from view * 5: (CodeStrip* flags, how many tabs, the note's characters, 0), then the note
/// on the shown text, 64 characters, four a uint, low byte first.
inbox uint4 ideCodeStrips[10];
/// A view's tabs, three rows each from (view * CodeMostTabs + tab) * 3: (CodeTab* flags, the name's characters, 0, 0),
/// then its name, 32 characters.
inbox uint4 ideCodeTabs[96];

const uint CodeMostViews = 2, CodeMostTabs = 16;
/// A strip's flags: its view shows; it stands alone (the session's only view); there is room for another; it can close.
const uint CodeStripShows = 1, CodeStripAlone = 2, CodeStripSplits = 4, CodeStripCloses = 8;
/// A tab's flags: it is the one shown; its text has unsaved changes.
const uint CodeTabPicked = 1, CodeTabDirty = 2;
/// ViewSlot's index past the tabs and their crosses.
const uint CodeNotePart = 32, CodeSplitPart = 33, CodeClosePart = 34, CodeStripPart = 35, CodeColumnPart = 36;

void Start()
{
    BuildStrips();
    LabelButtons();
}

/// Every press on a strip is an Ask.
public void TakePresses()
{
    AskTab();
    AskCross();
    AskSplit();
    AskClose();
}

/// The strips say what the host sent: what shows, which tab is picked, the tabs' names and the notes.
public void Show()
{
    Appear();
    Vanish();
    Pick();
    Unpick();
    NameTabs();
    WriteNotes();
}

void BuildStrips(CodeViews views)
{
    for (uint v = 0; v < CodeMostViews; v++) {
        Entity column = cmd.Spawn(CodeColumn, ViewSlot(v, CodeColumnPart));
        cmd.AddChild(views, column);
        Entity strip = cmd.Spawn(CodeStrip, ViewSlot(v, CodeStripPart));
        cmd.AddChild(column, strip);
        for (uint t = 0; t < CodeMostTabs; t++) {
            Entity tab = cmd.Spawn(CodeTab, ViewSlot(v, t));
            cmd.AddChild(strip, tab);
            Entity cross = cmd.Spawn(TabCross, ViewSlot(v, CodeMostTabs + t));
            cmd.AddChild(strip, cross);
        }
        Entity note = cmd.Spawn(StripNote, ViewSlot(v, CodeNotePart));
        cmd.AddChild(strip, note);
        Entity split = cmd.Spawn(SplitButton, ViewSlot(v, CodeSplitPart));
        cmd.AddChild(strip, split);
        Entity close = cmd.Spawn(CloseButton, ViewSlot(v, CodeClosePart));
        cmd.AddChild(strip, close);
    }
}

/// The words that never change: a cross, SPLIT and CLOSE.
void LabelButtons(in ViewSlot s, ref text.Text t)
{
    if (s.index >= CodeMostTabs && s.index < CodeMostTabs * 2) text.textAdd(t, "×");
    else if (s.index == CodeSplitPart) text.textAdd(t, "SPLIT");
    else if (s.index == CodeClosePart) text.textAdd(t, "CLOSE");
}

void Appear(Entity e, in ViewSlot s, ui.Hidden)
{
    if (shows(s.view, s.index, ideCodeStrips.count)) cmd.Remove(e, ui.Hidden);
}

void Vanish(Entity e, in ViewSlot s, !ui.Hidden)
{
    if (!shows(s.view, s.index, ideCodeStrips.count)) cmd.Add(e, ui.Hidden);
}

void Pick(Entity e, CodeTab tab, !ui.Picked)
{
    if ((tabRow(tab.view, tab.index, ideCodeTabs.count).x & CodeTabPicked) != 0) cmd.Add(e, ui.Picked);
}

void Unpick(Entity e, CodeTab tab, ui.Picked)
{
    if ((tabRow(tab.view, tab.index, ideCodeTabs.count).x & CodeTabPicked) == 0) cmd.Remove(e, ui.Picked);
}

/// A tab says its text's name, with a star while the text has unsaved changes.
void NameTabs(CodeTab tab, ref text.Text t)
{
    uint at = (tab.view * CodeMostTabs + tab.index) * 3;
    if (ideCodeTabs.count < at + 3) return;
    uint4 head = ideCodeTabs[at];
    text.textClear(t);
    for (uint k = 0; k < min(head.y, 32); k++) text.textPut(t, charAt(ideCodeTabs[at + 1 + (k >> 4)], k));
    if ((head.x & CodeTabDirty) != 0) text.textAdd(t, " *");
}

/// A strip's note on its shown text: read-only, and why.
void WriteNotes(StripNote note, ref text.Text t)
{
    uint at = note.view * 5;
    if (ideCodeStrips.count < at + 5) return;
    text.textClear(t);
    for (uint k = 0; k < min(ideCodeStrips[at].z, 64); k++) text.textPut(t, charAt(ideCodeStrips[at + 1 + (k >> 4)], k));
}

void AskTab(CodeTab tab, ui.Pressed[] presses)
{
    if ((presses[0].buttons & 1) != 0) cmd.Emit(Ask(Verb.ShowTab, presses[0].buttons, (tab.view << 8) | tab.index));
}

void AskCross(TabCross cross, ui.Pressed[] presses)
{
    if ((presses[0].buttons & 1) != 0) cmd.Emit(Ask(Verb.CloseTab, presses[0].buttons, (cross.view << 8) | (cross.index - CodeMostTabs)));
}

void AskSplit(SplitButton split, ui.Pressed[] presses)
{
    if ((presses[0].buttons & 1) != 0) cmd.Emit(Ask(Verb.Split, presses[0].buttons, split.view << 8));
}

void AskClose(CloseButton close, ui.Pressed[] presses)
{
    if ((presses[0].buttons & 1) != 0) cmd.Emit(Ask(Verb.CloseView, presses[0].buttons, close.view << 8));
}

/// Whether a part of view <view>'s chrome shows, from what the host sent (<sent> rows of it).
bool shows(uint view, uint index, uint sent)
{
    if (sent < (view + 1) * 5) return false;
    uint4 strip = ideCodeStrips[view * 5];
    uint tabs = min(strip.y, CodeMostTabs);
    bool alone = (strip.x & CodeStripAlone) != 0;
    if ((strip.x & CodeStripShows) == 0) return false;
    if (index == CodeColumnPart) return true;
    if (index == CodeStripPart) return alone || tabs > 1;
    if (index < CodeMostTabs) return index < tabs;
    if (index < CodeMostTabs * 2) return tabs > 1 && index - CodeMostTabs < tabs;
    if (index == CodeNotePart) return strip.z > 0;
    if (index == CodeSplitPart) return alone && (strip.x & CodeStripSplits) != 0;
    if (index == CodeClosePart) return (strip.x & CodeStripCloses) != 0;
    return false;
}

/// A tab's first row, of the <sent> the host sent; zeros past them.
uint4 tabRow(uint view, uint tab, uint sent)
{
    uint at = (view * CodeMostTabs + tab) * 3;
    return sent >= at + 3 ? ideCodeTabs[at] : uint4(0, 0, 0, 0);
}
