module ide.code_tabs;
using ui.ui2d as ui;
using engine.text as text;
using ide.events;
using ide.code_components;
using ide.code_prefabs;
using ide.code_singletons;
using ide.code_text;

// The tab strip above each code view (Docs/engine.md §2). The host sends the strips and tabs every frame (`ideCodeStrips`,
// `ideCodeTabs`). Clicks emit a Request (ShowTab, CloseTab, Split or CloseView), which the host carries out.
//
// What is visible: a view if the host sent it; a strip if it has two or more tabs or its view is the only one; a tab's close
// button if there is another tab; SPLIT if the view is the only one and there is room for a second.

/// Five rows per view, from view * 5: (CodeStrip… flags, tab count, note length, 0), then the note about the open file, 64
/// characters, four per uint, low byte first.
inbox uint4 ideCodeStrips[10];
/// Three rows per tab, from (view * MaxCodeTabs + tab) * 3: (CodeTab… flags, name length, 0, 0), then the name, 32
/// characters.
inbox uint4 ideCodeTabs[96];

const uint MaxCodeViews = 2, MaxCodeTabs = 16;
/// Strip flags: the view is visible, it is the only view, it can be split, it can be closed.
const uint CodeStripVisible = 1, CodeStripOnlyView = 2, CodeStripCanSplit = 4, CodeStripCanClose = 8;
/// Tab flags: the tab is selected, its file has unsaved changes.
const uint CodeTabSelected = 1, CodeTabDirty = 2;
/// ViewSlot.index of the widgets that aren't tabs or tab close buttons.
const uint CodeNotePart = 32, CodeSplitPart = 33, CodeClosePart = 34, CodeStripPart = 35, CodeViewPart = 36;

void Start()
{
    SpawnTabStrips();
    SetButtonText();
}

/// Emits a Request for each click on a strip.
public void HandleClicks()
{
    RequestShowTab();
    RequestCloseTab();
    RequestSplit();
    RequestCloseView();
}

/// Updates visibility, the selected tabs, the tab names and the notes from what the host sent.
public void Update()
{
    ShowParts();
    HideParts();
    SelectTabs();
    DeselectTabs();
    UpdateTabNames();
    UpdateNotes();
}

void SpawnTabStrips(CodeViews views)
{
    for (uint v = 0; v < MaxCodeViews; v++) {
        Entity codeView = cmd.Spawn(CodeView, ViewSlot(v, CodeViewPart));
        cmd.AddChild(views, codeView);
        Entity strip = cmd.Spawn(CodeTabStrip, ViewSlot(v, CodeStripPart));
        cmd.AddChild(codeView, strip);
        for (uint t = 0; t < MaxCodeTabs; t++) {
            Entity tab = cmd.Spawn(CodeTab, ViewSlot(v, t));
            cmd.AddChild(strip, tab);
            Entity closeTab = cmd.Spawn(TabCloseButton, ViewSlot(v, MaxCodeTabs + t));
            cmd.AddChild(strip, closeTab);
        }
        Entity note = cmd.Spawn(TabStripNote, ViewSlot(v, CodeNotePart));
        cmd.AddChild(strip, note);
        Entity split = cmd.Spawn(SplitButton, ViewSlot(v, CodeSplitPart));
        cmd.AddChild(strip, split);
        Entity close = cmd.Spawn(CloseButton, ViewSlot(v, CodeClosePart));
        cmd.AddChild(strip, close);
    }
}

/// Sets the text of the buttons, which never changes.
void SetButtonText(in ViewSlot s, ref text.Text t)
{
    if (s.index >= MaxCodeTabs && s.index < MaxCodeTabs * 2) text.textAdd(t, "×");
    else if (s.index == CodeSplitPart) text.textAdd(t, "SPLIT");
    else if (s.index == CodeClosePart) text.textAdd(t, "CLOSE");
}

void ShowParts(Entity e, in ViewSlot s, ui.Hidden)
{
    if (isVisible(s.view, s.index, ideCodeStrips.count)) cmd.Remove(e, ui.Hidden);
}

void HideParts(Entity e, in ViewSlot s, !ui.Hidden)
{
    if (!isVisible(s.view, s.index, ideCodeStrips.count)) cmd.Add(e, ui.Hidden);
}

void SelectTabs(Entity e, CodeTab tab, !ui.Selected)
{
    if ((tabRow(tab.view, tab.index, ideCodeTabs.count).x & CodeTabSelected) != 0) cmd.Add(e, ui.Selected);
}

void DeselectTabs(Entity e, CodeTab tab, ui.Selected)
{
    if ((tabRow(tab.view, tab.index, ideCodeTabs.count).x & CodeTabSelected) == 0) cmd.Remove(e, ui.Selected);
}

/// Sets each tab's text to its file name, with a * if the file has unsaved changes.
void UpdateTabNames(CodeTab tab, ref text.Text t)
{
    uint at = (tab.view * MaxCodeTabs + tab.index) * 3;
    if (ideCodeTabs.count < at + 3) return;
    uint4 head = ideCodeTabs[at];
    text.textClear(t);
    for (uint k = 0; k < min(head.y, 32); k++) text.textAddChar(t, charAt(ideCodeTabs[at + 1 + (k >> 4)], k));
    if ((head.x & CodeTabDirty) != 0) text.textAdd(t, " *");
}

/// Sets each strip's note, for example why the open file is read-only.
void UpdateNotes(TabStripNote note, ref text.Text t)
{
    uint at = note.view * 5;
    if (ideCodeStrips.count < at + 5) return;
    text.textClear(t);
    for (uint k = 0; k < min(ideCodeStrips[at].z, 64); k++) text.textAddChar(t, charAt(ideCodeStrips[at + 1 + (k >> 4)], k));
}

void RequestShowTab(CodeTab tab, ui.Clicked[] clicks)
{
    if ((clicks[0].buttons & 1) != 0) cmd.Emit(Request(RequestKind.ShowTab, clicks[0].buttons, (tab.view << 8) | tab.index));
}

void RequestCloseTab(TabCloseButton closeTab, ui.Clicked[] clicks)
{
    if ((clicks[0].buttons & 1) != 0) cmd.Emit(Request(RequestKind.CloseTab, clicks[0].buttons, (closeTab.view << 8) | (closeTab.index - MaxCodeTabs)));
}

void RequestSplit(SplitButton split, ui.Clicked[] clicks)
{
    if ((clicks[0].buttons & 1) != 0) cmd.Emit(Request(RequestKind.Split, clicks[0].buttons, split.view << 8));
}

void RequestCloseView(CloseButton close, ui.Clicked[] clicks)
{
    if ((clicks[0].buttons & 1) != 0) cmd.Emit(Request(RequestKind.CloseView, clicks[0].buttons, close.view << 8));
}

/// Whether widget `index` of a view is visible. `rowCount` is the number of rows in ideCodeStrips.
bool isVisible(uint view, uint index, uint rowCount)
{
    if (rowCount < (view + 1) * 5) return false;
    uint4 strip = ideCodeStrips[view * 5];
    uint tabs = min(strip.y, MaxCodeTabs);
    bool onlyView = (strip.x & CodeStripOnlyView) != 0;
    if ((strip.x & CodeStripVisible) == 0) return false;
    if (index == CodeViewPart) return true;
    if (index == CodeStripPart) return onlyView || tabs > 1;
    if (index < MaxCodeTabs) return index < tabs;
    if (index < MaxCodeTabs * 2) return tabs > 1 && index - MaxCodeTabs < tabs;
    if (index == CodeNotePart) return strip.z > 0;
    if (index == CodeSplitPart) return onlyView && (strip.x & CodeStripCanSplit) != 0;
    if (index == CodeClosePart) return (strip.x & CodeStripCanClose) != 0;
    return false;
}

/// The first row of a tab, or 0 if the host didn't send it. `rowCount` is the number of rows in ideCodeTabs.
uint4 tabRow(uint view, uint tab, uint rowCount)
{
    uint at = (view * MaxCodeTabs + tab) * 3;
    return rowCount >= at + 3 ? ideCodeTabs[at] : uint4(0, 0, 0, 0);
}
