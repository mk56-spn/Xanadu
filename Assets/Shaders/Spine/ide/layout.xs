module ide.layout;
using ui.ui2d as ui;
using ui.dock as dock;
using ui.theme;
using ide.code_singletons;
using ide.singletons;
using ide.components;
using ide.game_panel;
using ide.explorer;
using ide.world;
using ide.resources as resources;
using ide.inspect as inspect;
using ide.output as output;
using ide.perf as perf;
using ide.timeline as timeline;
using ide.data as data;
using ide.code as code;
using ide.projects as projects;

// The IDE's layout (Docs/engine.md §1.4): one dock over the whole world, each panel a tab of it. Every panel runs in this
// world; INSPECT still keeps a HostPlace below its body for the code's problems and values, and DATA keeps one for images.
// Every HostPlace (DATA's image slot, INSPECT's slot, and the game's viewport) is reported in idePlaces.
//
// The host keeps the dock between runs (user://shader-ide/dock). Report sends it in ideDock every frame; at start the host
// sends back what it kept in ideDockWas, and Start builds the dock from it. A row is (kind, a, b, 0), in preorder: a split
// (RowSplit, 0 side by side or 1 one above the other, its ratio as asuint) followed by its two panes; a stack (RowStack,
// its number of tabs) followed by its tabs; a tab (RowTab, its panel, 1 if in front).

/// The panels, numbered as the host's IdeSlot… (IdeWorld.cs).
public const uint GamePanel = 0, ExplorerPanel = 1, ResourcesPanel = 2, CodePanelTab = 3, InspectPanel = 4, DataPanel = 5,
    PerfPanel = 6, OutputPanel = 7, WorldPanel = 8, TimelinePanel = 9, Panels = 10;

/// On each tab of the dock: the panel it holds.
public component PanelTab { uint panel; }

/// Each panel's tab.
singleton PanelTabs { Entity tabs[10]; }

/// The dock's root, filling the world. It draws nothing: the stacks and splitters cover it.
public singleton IdeDock : ui.Widget { ui.Grow(1); }

const uint DockRows = 32, RowSplit = 1, RowStack = 2, RowTab = 3;
/// What the host kept: row 0 is (1, how many rows follow, 0, 0); no rows means the first layout.
inbox uint4 ideDockWas[33];
/// The dock now: row 0 is (how many rows follow, 0, 0, 0).
outbox uint4 ideDock[33];
/// Where each panel's tab was laid out this frame, in the world's pixels: (left, top, width, height); all 0 while hidden.
outbox float4 idePlaces[10];

void Start() { BuildDock(); }

/// The dock and the panels' places are in ideDock and idePlaces. Call it after ui.Layout.
public void Report() { ReportDock(); ReportPlaces(); }

/// The panel the host asked to show, if any, is in front of its stack.
public void ShowAskedPanel()
{
    uint asked = RequestState.panelAsked;
    RequestState.panelAsked = 0;
    if (asked != 0 && asked <= Panels && has<dock.Tab>(PanelTabs.tabs[asked - 1])) dock.showTab(PanelTabs.tabs[asked - 1]);
}

Characters panelTitle(uint panel)
{
    if (panel == GamePanel) return "GAME";
    if (panel == ExplorerPanel) return "EXPLORER";
    if (panel == ResourcesPanel) return "RESOURCES";
    if (panel == CodePanelTab) return "CODE";
    if (panel == InspectPanel) return "INSPECT";
    if (panel == DataPanel) return "DATA";
    if (panel == PerfPanel) return "PERF";
    if (panel == WorldPanel) return "WORLD";
    if (panel == TimelinePanel) return "TIMELINE";
    return "OUTPUT";
}

/// The first layout: the explorer and resources over the world on the left; the game over the inspector, OUTPUT, DATA,
/// PERF and TIMELINE in the middle; the code on the right.
const uint FirstRows = 19;
uint4 firstRow(uint i)
{
    uint4 rows[19] = {
        uint4(RowSplit, 0, asuint(0.165), 0),
        uint4(RowSplit, 1, asuint(0.55), 0),
        uint4(RowStack, 2, 0, 0), uint4(RowTab, ExplorerPanel, 1, 0), uint4(RowTab, ResourcesPanel, 0, 0),
        uint4(RowStack, 1, 0, 0), uint4(RowTab, WorldPanel, 1, 0),
        uint4(RowSplit, 0, asuint(0.555), 0),
        uint4(RowSplit, 1, asuint(0.66), 0),
        uint4(RowStack, 1, 0, 0), uint4(RowTab, GamePanel, 1, 0),
        uint4(RowStack, 5, 0, 0), uint4(RowTab, InspectPanel, 1, 0), uint4(RowTab, OutputPanel, 0, 0),
        uint4(RowTab, DataPanel, 0, 0), uint4(RowTab, PerfPanel, 0, 0), uint4(RowTab, TimelinePanel, 0, 0),
        uint4(RowStack, 1, 0, 0), uint4(RowTab, CodePanelTab, 1, 0) };
    return rows[min(i, FirstRows - 1)];
}

/// The panels (a bit each) that rows hold when they make one whole dock: splits with two panes and ratios the dock allows,
/// stacks of at least one tab and only tabs, each panel at most once, nothing left over or missing. BadRows otherwise.
const uint BadRows = 0x80000000;
uint panelsIn(uint4 rows[DockRows], uint count)
{
    if (count == 0) return BadRows;
    uint wants[DockRows + 1];
    bool inStack[DockRows + 1];
    wants[0] = 1;
    inStack[0] = false;
    uint depth = 1, seen = 0;
    for (uint r = 0; r < count; r++) {
        while (depth > 1 && wants[depth - 1] == 0) depth--;
        if (wants[depth - 1] == 0) return BadRows;
        wants[depth - 1]--;
        uint4 row = rows[r];
        bool tab = row.x == RowTab;
        if (tab != inStack[depth - 1]) return BadRows;
        if (tab) {
            if (row.y >= Panels || (seen & (1 << row.y)) != 0) return BadRows;
            seen |= 1 << row.y;
            continue;
        }
        if (depth > DockRows) return BadRows;
        if (row.x == RowSplit) {
            float ratio = asfloat(row.z);
            if (row.y > 1 || !(ratio >= dock.MinRatio && ratio <= dock.MaxRatio)) return BadRows;
            wants[depth] = 2;
            inStack[depth] = false;
        } else if (row.x == RowStack) {
            if (row.y == 0 || row.y > Panels) return BadRows;
            wants[depth] = row.y;
            inStack[depth] = true;
        } else return BadRows;
        depth++;
    }
    for (uint d = 0; d < depth; d++) if (wants[d] != 0) return BadRows;
    return seen;
}

/// Builds the dock from the kept rows when they make a whole dock, else from the first layout. A panel added since the
/// rows were kept goes behind the others in PERF's stack.
void BuildDock()
{
    uint4 rows[DockRows];
    uint count = ideDockWas.count > 0 ? min(ideDockWas[0].y, min(ideDockWas.count - 1, DockRows)) : 0;
    for (uint i = 0; i < count; i++) rows[i] = ideDockWas[i + 1];
    uint seen = panelsIn(rows, count);
    if (seen == BadRows || count + Panels > DockRows) {
        count = FirstRows;
        for (uint i = 0; i < count; i++) rows[i] = firstRow(i);
        seen = (1 << Panels) - 1;
    }
    uint stack = DockRows, last = DockRows;
    for (uint r = 0; r < count; r++) {
        if (rows[r].x == RowStack) { last = r; if (stack == DockRows) stack = r; }
        if (rows[r].x == RowTab && rows[r].y == PerfPanel) stack = last;
    }
    for (uint panel = 0; panel < Panels; panel++) {
        if ((seen & (1 << panel)) != 0 || stack == DockRows) continue;
        uint at = stack + 1 + rows[stack].y;
        for (uint r = count; r > at; r--) rows[r] = rows[r - 1];
        rows[at] = uint4(RowTab, panel, 0, 0);
        rows[stack].y++;
        count++;
    }

    // Each row goes under the innermost parent that still wants children.
    Entity parents[DockRows + 1];
    uint wants[DockRows + 1];
    parents[0] = IdeDock;
    wants[0] = 1;
    uint depth = 1;
    for (uint r = 0; r < count; r++) {
        while (depth > 1 && wants[depth - 1] == 0) depth--;
        Entity parent = parents[depth - 1];
        wants[depth - 1]--;
        uint4 row = rows[r];
        if (row.x == RowSplit) {
            parents[depth] = dock.addSplit(parent, row.y == 0 ? ui.Horizontal : ui.Vertical, asfloat(row.z));
            wants[depth++] = 2;
        } else if (row.x == RowStack) {
            parents[depth] = dock.addStack(parent);
            wants[depth++] = row.y;
        } else {
            Entity tab = dock.addTab(parent, panelTitle(row.y));
            cmd.Add(tab, PanelTab(row.y));
            PanelTabs.tabs[row.y] = tab;
            if (row.z != 0) cmd.Add(tab, dock.Front);
            if (row.y == CodePanelTab) { cmd.AddChild(tab, CodePanel); cmd.Add(CodePanel, HostPlace(CodePanelTab)); }
            else if (row.y == GamePanel) cmd.AddChild(tab, GameArea);
            else if (row.y == ExplorerPanel) cmd.AddChild(tab, Explorer);
            else if (row.y == WorldPanel) cmd.AddChild(tab, World);
            else if (row.y == ResourcesPanel) cmd.AddChild(tab, resources.ResourcesPanel);
            else if (row.y == InspectPanel) cmd.AddChild(tab, inspect.InspectPanel);
            else if (row.y == OutputPanel) cmd.AddChild(tab, output.OutputPanel);
            else if (row.y == DataPanel) cmd.AddChild(tab, data.DataPanel);
            else if (row.y == PerfPanel) cmd.AddChild(tab, perf.PerfPanel);
            else if (row.y == TimelinePanel) cmd.AddChild(tab, timeline.TimelinePanel);
            else cmd.Add(tab, HostPlace(row.y));
        }
    }
    cmd.AddChild(IdeDock, code.CodeView0);
    cmd.AddChild(IdeDock, code.CodeView1);
    cmd.AddChild(IdeDock, projects.ProjectOverlay);
    cmd.AddChild(IdeDock, timeline.TimelineTip);
}

/// Writes the dock's splits, stacks and tabs to ideDock, in preorder.
void ReportDock()
{
    Entity nodes[DockRows];
    uint top = 0, count = 0;
    if (childCount(IdeDock) != 0) nodes[top++] = childAt(IdeDock, 0);
    while (top > 0) {
        Entity n = nodes[--top];
        if (has<dock.Split>(n)) {
            uint direction = get<ui.Stack>(n).direction == ui.Horizontal ? 0 : 1;
            if (count < DockRows) ideDock[1 + count++] = uint4(RowSplit, direction, asuint(get<dock.SplitRatio>(n).ratio), 0);
        } else if (has<dock.TabStack>(n)) {
            uint tabs = 0;
            for (uint i = 0; i < childCount(n); i++) if (has<PanelTab>(childAt(n, i))) tabs++;
            if (count < DockRows) ideDock[1 + count++] = uint4(RowStack, tabs, 0, 0);
        } else if (has<PanelTab>(n)) {
            if (count < DockRows) ideDock[1 + count++] = uint4(RowTab, get<PanelTab>(n).panel, has<dock.Front>(n) ? 1 : 0, 0);
            continue;
        }
        // Last child first, so that the first comes off the stack first.
        for (uint i = childCount(n); i > 0; i--) {
            Entity c = childAt(n, i - 1);
            if ((has<dock.Split>(c) || has<dock.TabStack>(c) || has<PanelTab>(c)) && top < DockRows) nodes[top++] = c;
        }
    }
    ideDock[0] = uint4(count, 0, 0, 0);
}

/// Keeps dock stacks see-through so host-drawn panels show under them. Call it before ui.Layout.
public void ClearStacks(ref ui.Style s, dock.TabStack) { s.background = ThemeClear; }

void ReportPlaces(in HostPlace p, in ui.Box b)
{
    if (p.panel < Panels) idePlaces[p.panel] = b.order != 0 ? b.rect : float4(0, 0, 0, 0);
}
