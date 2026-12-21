module ide.resources;
using engine.text as text;
using ui.ui2d as ui;
using ui.tree as tree;
using ui.theme;
using ide.events;

// The RESOURCES panel (Docs/engine.md §1.4): the open stack's plan on ui.tree (tree 5). The host sends rows
// (`ideResourceRows`, actions in `ideResourceActs`, numbered by `ideResourceAt`) and the head title (`ideResourceTitle`).
// Left click on a pass or resource asks PickPlan; right or middle click on a watchable resource (or WATCH in the head for the
// selected row) asks Watch.

const uint ResourcesTree = 5;
const uint MaxRows = 256;
const uint ActPlan = 1, ThingWatchable = 1, ThingWatched = 2;

inbox tree.TreeItem ideResourceRows[256];
inbox uint4 ideResourceActs[256];
/// (rows number, row count, 0, 0).
inbox uint4 ideResourceAt[1];
/// Head title: 48 characters, four per uint, low byte first.
inbox uint4 ideResourceTitle[3];
/// (rows number taken + 1, 0, 0, 0).
outbox uint4 ideResourcesAck[1];

pool Buffer acts { type: uint4, rows: 256 };

public singleton ResourcesPanel : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Style(ThemeSurface, ThemeText, 0); }
singleton Head : ui.Row { ui.Box(float2(0, 0), 6); ui.Stack(ui.Horizontal, 6, 0.5); }
singleton WatchButton : ui.Button { ui.Hidden; ui.Box(float2(0, 24), 8); ui.Style(ThemeClear, ThemeText, 4); ui.buttonText("WATCH", 13); }
singleton Title : ui.Label { ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 13); }
singleton Rule : ui.Widget { ui.Box(float2(0, 1)); ui.Style(ThemeHairline, ThemeText, 0); }

singleton ResourcesState {
    Entity rows;
    uint sent;
    uint copy;
    uint selPlace;          // selected row place + 1 (0 = none)
    uint selKey;            // selected row key
}

void Start()
{
    cmd.AddChild(ResourcesPanel, Head);
    cmd.AddChild(ResourcesPanel, Rule);
    cmd.AddChild(Head, WatchButton);
    cmd.AddChild(Head, Title);
    ResourcesState.rows = tree.addTree(ResourcesPanel, ResourcesTree);
}

/// Copies new resource rows from the host into the tree. Call it before tree.HandleInput.
public void TakeData()
{
    TakeHeader();
    if (ResourcesState.copy != 0) { CopyRows(); BumpTree(); }
}

/// Turns tree picks and the WATCH button into requests. Call it after tree.HandleInput and before ide.requests' Send.
public void HandleInput() { HearChosen(); HearWatchButton(); }

/// Updates the head title, WATCH button and host ack. Call it before ui.Layout.
public void Update() { UpdateHead(); Acknowledge(); }

void TakeHeader()
{
    ResourcesState.copy = 0;
    if (ideResourceAt.count == 0) return;
    uint4 head = ideResourceAt[0];
    if (head.x + 1 == ResourcesState.sent || ideResourceRows.count < head.y || ideResourceActs.count < head.y) return;
    ResourcesState.sent = head.x + 1;
    ResourcesState.copy = 1;
}

[Threads(256)]
void CopyRows(uint slot)
{
    if (slot < ideResourceRows.count) tree.setItem(ResourcesTree, slot, ideResourceRows[slot]);
    if (slot < ideResourceActs.count) acts[slot] = ideResourceActs[slot];
}

void BumpTree()
{
    uint count = min(ideResourceAt[0].y, MaxRows);
    tree.itemsChanged(ResourcesState.rows, count);
    uint found = 0;
    for (uint i = 0; i < count; i++) if (ideResourceRows[i].key == ResourcesState.selKey) found = i + 1;
    ResourcesState.selPlace = found;
}

void HearChosen(tree.TreeChosen c)
{
    if (c.tree != ResourcesState.rows) return;
    ResourcesState.selPlace = c.item + 1;
    ResourcesState.selKey = c.key;
    uint4 act = acts[min(c.item, MaxRows - 1)];
    if (act.x != ActPlan) return;
    bool left = (c.buttons & 1) != 0;
    if (!left && (act.z & ThingWatchable) == 0) return;
    cmd.Emit(Request(left ? PickPlan : Watch, 1, act.y));
}

void HearWatchButton()
{
    if (ui.PointerState.clicked != WatchButton || (ui.PointerState.buttons & 1) == 0) return;
    uint place = ResourcesState.selPlace;
    uint4 act = place != 0 ? acts[place - 1] : uint4(0);
    if (act.x == ActPlan && (act.z & ThingWatchable) != 0) cmd.Emit(Request(Watch, 1, act.y));
}

void UpdateHead()
{
    text.Text* t = at<text.Text>(Title);
    text.textClear(*t);
    for (uint i = 0; i < 48 && (i >> 4) < ideResourceTitle.count; i++) {
        uint4 row = ideResourceTitle[i >> 4];
        uint c = (row[(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF;
        if (c == 0) break;
        text.textAddChar(*t, c);
    }
    uint place = ResourcesState.selPlace;
    uint4 act = place != 0 ? acts[place - 1] : uint4(0);
    bool shows = act.x == ActPlan && (act.z & ThingWatchable) != 0;
    bool lit = shows && (act.z & ThingWatched) != 0;
    cmd.Set(WatchButton, ui.Hidden, !shows);
    cmd.Set(WatchButton, ui.Selected, lit);
    text.setText(WatchButton, lit ? "WATCHING" : "WATCH");
}

void Acknowledge()
{
    ideResourcesAck[0] = uint4(ResourcesState.sent, 0, 0, 0);
}
