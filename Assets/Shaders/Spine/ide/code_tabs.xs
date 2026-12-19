module ide.code_tabs;
use ui.ui2d as ui;
use engine.text;
use ide.events;
use ide.code_components;
use ide.code_prefabs;
use ide.code_singletons;
use ide.code_words;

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

const uint CodeViews = 2u, CodeMostTabs = 16u;
/// A strip's flags: its view shows; it stands alone (the session's only view); there is room for another; it can close.
const uint CodeStripShows = 1u, CodeStripAlone = 2u, CodeStripSplits = 4u, CodeStripCloses = 8u;
/// A tab's flags: it is the one shown; its text has unsaved changes.
const uint CodeTabPicked = 1u, CodeTabDirty = 2u;
/// ViewSlot's index past the tabs and their crosses.
const uint CodeNotePart = 32u, CodeSplitPart = 33u, CodeClosePart = 34u, CodeStripPart = 35u, CodeColumnPart = 36u;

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
    for (uint v = 0u; v < CodeViews; v++) {
        Entity column = cmd.Spawn(CodeColumn, ViewSlot(v, CodeColumnPart));
        cmd.AddChild(views, column);
        Entity strip = cmd.Spawn(CodeStrip, ViewSlot(v, CodeStripPart));
        cmd.AddChild(column, strip);
        for (uint t = 0u; t < CodeMostTabs; t++) {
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

/// The words that never change: a cross's "x", SPLIT and CLOSE.
void LabelButtons(in ViewSlot s, ref Text t)
{
    if (s.index >= CodeMostTabs && s.index < CodeMostTabs * 2u) {
        textClear(t);
        textPut(t, 0x78u);
    } else if (s.index == CodeSplitPart) {
        textClear(t);
        putWord(t, 0x494C5053u);
        putWord(t, 0x54u);
    } else if (s.index == CodeClosePart) {
        textClear(t);
        putWord(t, 0x534F4C43u);
        putWord(t, 0x45u);
    }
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
    if ((tabRow(tab.view, tab.index, ideCodeTabs.count).x & CodeTabPicked) != 0u) cmd.Add(e, ui.Picked);
}

void Unpick(Entity e, CodeTab tab, ui.Picked)
{
    if ((tabRow(tab.view, tab.index, ideCodeTabs.count).x & CodeTabPicked) == 0u) cmd.Remove(e, ui.Picked);
}

/// A tab says its text's name, with a star while the text has unsaved changes.
void NameTabs(CodeTab tab, ref Text t)
{
    uint at = (tab.view * CodeMostTabs + tab.index) * 3u;
    if (ideCodeTabs.count < at + 3u) return;
    uint4 head = ideCodeTabs[at];
    Text now = t;
    textClear(now);
    for (uint k = 0u; k < min(head.y, 32u); k++) textPut(now, charAt(ideCodeTabs[at + 1u + (k >> 4)], k));
    if ((head.x & CodeTabDirty) != 0u) {
        textPut(now, 0x20u);
        textPut(now, 0x2Au);
    }
    if (!sameText(now, t)) t = now;
}

/// A strip's note on its shown text: read-only, and why.
void WriteNotes(StripNote note, ref Text t)
{
    uint at = note.view * 5u;
    if (ideCodeStrips.count < at + 5u) return;
    Text now = t;
    textClear(now);
    for (uint k = 0u; k < min(ideCodeStrips[at].z, 64u); k++) textPut(now, charAt(ideCodeStrips[at + 1u + (k >> 4)], k));
    if (!sameText(now, t)) t = now;
}

void AskTab(CodeTab tab, ui.Pressed[] presses)
{
    if ((presses[0].buttons & 1u) != 0u) cmd.Emit(Ask(Verb.ShowTab, presses[0].buttons, (tab.view << 8u) | tab.index));
}

void AskCross(TabCross cross, ui.Pressed[] presses)
{
    if ((presses[0].buttons & 1u) != 0u) cmd.Emit(Ask(Verb.CloseTab, presses[0].buttons, (cross.view << 8u) | (cross.index - CodeMostTabs)));
}

void AskSplit(SplitButton split, ui.Pressed[] presses)
{
    if ((presses[0].buttons & 1u) != 0u) cmd.Emit(Ask(Verb.Split, presses[0].buttons, split.view << 8u));
}

void AskClose(CloseButton close, ui.Pressed[] presses)
{
    if ((presses[0].buttons & 1u) != 0u) cmd.Emit(Ask(Verb.CloseView, presses[0].buttons, close.view << 8u));
}

/// Whether a part of view <view>'s chrome shows, from what the host sent (<sent> rows of it).
bool shows(uint view, uint index, uint sent)
{
    if (sent < (view + 1u) * 5u) return false;
    uint4 strip = ideCodeStrips[view * 5u];
    uint tabs = min(strip.y, CodeMostTabs);
    bool alone = (strip.x & CodeStripAlone) != 0u;
    if ((strip.x & CodeStripShows) == 0u) return false;
    if (index == CodeColumnPart) return true;
    if (index == CodeStripPart) return alone || tabs > 1u;
    if (index < CodeMostTabs) return index < tabs;
    if (index < CodeMostTabs * 2u) return tabs > 1u && index - CodeMostTabs < tabs;
    if (index == CodeNotePart) return strip.z > 0u;
    if (index == CodeSplitPart) return alone && (strip.x & CodeStripSplits) != 0u;
    if (index == CodeClosePart) return (strip.x & CodeStripCloses) != 0u;
    return false;
}

/// A tab's first row, of the <sent> the host sent; zeros past them.
uint4 tabRow(uint view, uint tab, uint sent)
{
    uint at = (view * CodeMostTabs + tab) * 3u;
    return sent >= at + 3u ? ideCodeTabs[at] : uint4(0u, 0u, 0u, 0u);
}
