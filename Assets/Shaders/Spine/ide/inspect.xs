module ide.inspect;
using engine.text as text;
using ui.ui2d as ui;
using ui.tree as tree;
using ui.number as numbers;
using ui.theme;
using ide.events;
using ide.components;
using ide.find as find;

// The INSPECT panel (Docs/engine.md §1.4): what is picked (a plan pass/resource, or a Spine entity) on ui.tree (tree 3),
// over HostPlace(InspectPanel) where the host still draws code problems and values. Entity fields are edited via up to four
// ui.number.NumberFields; + ADD swaps in the kinds picker (tree 4).

const uint InspectPanelPlace = 4;
const uint InspectTree = 3, KindsTree = 4;
const uint MaxRows = 256, MaxKinds = 1024;

const uint ActPlan = 1, ActEntity = 2, ActField = 3, ActKind = 4, ActValue = 5;
/// Added to a value's number in ShowHistory's request when it is a singleton's, not the picked entity's.
const uint SingletonValue = 0x80000000;
const uint FieldFloat = 0, FieldInt = 1, FieldUInt = 2, FieldEditable = 256;
const uint FlagShows = 1, FlagWatchable = 2, FlagWatched = 4, FlagPass = 8,
    FlagEntity = 16, FlagParent = 32, FlagParentPick = 64, FlagEditable = 128;
const uint AddVerb = 1000;

inbox tree.TreeItem ideInspectRows[256];
inbox uint4 ideInspectActs[256];
inbox float4 ideInspectNums[256];
/// (rows number, row count, Flag* bits, pass/resource number + 1), (kinds number, kind count, 0, 0).
inbox uint4 ideInspectAt[2];
/// Head title: 48 characters, four per uint, low byte first.
inbox uint4 ideInspectTitle[3];
/// Picker rows: every component, tag and prefab, each key its number among them + 1.
inbox tree.TreeItem ideKinds[1024];

/// (rows number taken + 1, kinds number taken + 1, 0, 0).
outbox uint4 ideInspectAck[1];
/// Newest field edit: (request number, field number, component count, done), then the four words.
outbox uint4 ideFieldEdit[2];

pool Buffer acts { type: uint4, rows: 256 };
pool Buffer nums { type: float4, rows: 256 };

component InspectButton { uint verb; }

public singleton InspectPanel : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 0, ui.Stretch); }
singleton Body : ui.Column { ui.Hidden; ui.Grow(3); ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Style(ThemeSurface, ThemeText, 0); }
singleton Head : ui.Row { ui.Box(float2(0, 0), 6); ui.Stack(ui.Horizontal, 4, 0.5); }
singleton Title : ui.Label { ui.Style(ThemeNone, ThemeAccent, 0); text.Text(size: 13); }
singleton Actions : ui.Row { ui.Hidden; ui.Box(float2(0, 0), 6); ui.Stack(ui.Horizontal, 4, 0.5); }
singleton Rule : ui.Widget { ui.Box(float2(0, 1)); ui.Style(ThemeHairline, ThemeText, 0); }
singleton PickerBox : ui.Column { ui.Hidden; ui.Grow(1); ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Style(ThemeInset, ThemeText, 0); }
singleton TreeBox : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 0, ui.Stretch); }
singleton FieldStrip : ui.Row { ui.Hidden; ui.Box(float2(0, 0), 6); ui.Stack(ui.Horizontal, 6, 0.5); }
singleton FieldLabel : ui.Label { ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 13); }
singleton Slot : ui.Widget { HostPlace(InspectPanelPlace); ui.Grow(1); }

prefab ActionButton : ui.Button { InspectButton; ui.Hidden; ui.Box(float2(0, 24), 8); ui.Style(ThemeClear, ThemeText, 4); text.Text(size: 13, align: text.TextCentre); }
prefab FieldInput : numbers.NumberField { ui.Hidden; ui.Grow(1); ui.Box(float2(48, 24), 6); }

singleton InspectState {
    Entity rows;
    Entity picker;
    Entity fields[4];
    uint sentRows;
    uint sentKinds;
    uint copyRows;
    uint copyKinds;
    uint selPlace;          // selected row place + 1 (0 = none)
    uint selKey;            // selected row key
    uint boundKey;          // field row key currently bound to the NumberFields
    uint picking;           // 1 while the kinds picker shows
    uint editCount;
    uint3 editMeta;         // field number, component count, done
    uint4 editWords;
}

/// The heading's buttons, then the actions'.
const uint HeadButtons = 3, ActionButtons = 7;
static const ui.Named Buttons[10] = {
    { Watch, "Watch" }, { RunTo, "Run to" }, { ShowHistory, "History" },
    { AddVerb, "+ Add" }, { RemoveKind, "Remove" }, { SpawnEntity, "+ Child" }, { Duplicate, "Duplicate" },
    { DeleteEntity, "Delete" }, { ParentPick, "Parent…" }, { Unparent, "Unparent" }
};

void Start()
{
    cmd.AddChild(InspectPanel, Body);
    cmd.AddChild(InspectPanel, Slot);
    cmd.AddChild(Body, Head);
    cmd.AddChild(Body, Actions);
    cmd.AddChild(Body, Rule);
    cmd.AddChild(Body, PickerBox);
    cmd.AddChild(Body, TreeBox);
    cmd.AddChild(Body, FieldStrip);
    cmd.AddChild(Body, find.HistoryBox);
    cmd.AddChild(Head, Title);
    cmd.AddChild(FieldStrip, FieldLabel);
    for (uint b = 0; b < HeadButtons + ActionButtons; b++)
        cmd.SpawnChild(b < HeadButtons ? Head : Actions, ActionButton, InspectButton(Buttons[b].verb), ui.buttonText(Buttons[b].words, 13));
    for (uint t = 0; t < 2; t++) {
        Entity made = tree.addTree(t == 0 ? PickerBox : TreeBox, t == 0 ? KindsTree : InspectTree);
        if (t == 0) InspectState.picker = made; else InspectState.rows = made;
    }
    for (uint k = 0; k < 4; k++) { Entity f = cmd.SpawnChild(FieldStrip, FieldInput); InspectState.fields[k] = f; }
}

/// Copies new inspect rows and kinds from the host. Call it before tree.HandleInput.
public void TakeData()
{
    TakeHeaders();
    if (InspectState.copyRows != 0 || InspectState.copyKinds != 0) { CopyItems(); BumpTrees(); }
}

/// Turns tree picks, action buttons and number edits into requests. Call it after tree.HandleInput and numbers.HandleInput,
/// before ide.requests' Send.
public void HandleInput() { HearChosen(); HearButtons(); HearFieldEdit(); }

/// Updates visibility, title, buttons, bound field inputs and host ack. Call it before numbers.Layout and ui.Layout.
public void Update() { UpdatePanel(); UpdateButtons(); BindField(); Acknowledge(); }

void TakeHeaders()
{
    InspectState.copyRows = 0;
    InspectState.copyKinds = 0;
    if (ideInspectAt.count < 2) return;
    uint4 rows = ideInspectAt[0], kinds = ideInspectAt[1];
    if (rows.x + 1 != InspectState.sentRows && ideInspectRows.count >= rows.y && ideInspectActs.count >= rows.y && ideInspectNums.count >= rows.y) {
        InspectState.sentRows = rows.x + 1;
        InspectState.copyRows = 1;
    }
    if (kinds.x + 1 != InspectState.sentKinds && ideKinds.count >= kinds.y) {
        InspectState.sentKinds = kinds.x + 1;
        InspectState.copyKinds = 1;
    }
}

[Threads(1024)]
void CopyItems(uint slot)
{
    if (InspectState.copyRows != 0 && slot < min(ideInspectRows.count, MaxRows)) {
        tree.setItem(InspectTree, slot, ideInspectRows[slot]);
        acts[slot] = ideInspectActs[slot];
        nums[slot] = ideInspectNums[slot];
    }
    if (InspectState.copyKinds != 0 && slot < ideKinds.count) tree.setItem(KindsTree, slot, ideKinds[slot]);
}

void BumpTrees()
{
    if (InspectState.copyRows != 0) {
        uint count = min(ideInspectAt[0].y, MaxRows);
        tree.itemsChanged(InspectState.rows, count);
        uint found = 0;
        for (uint i = 0; i < count; i++) if (ideInspectRows[i].key == InspectState.selKey) found = i + 1;
        InspectState.selPlace = found;
    }
    if (InspectState.copyKinds != 0) tree.itemsChanged(InspectState.picker, min(ideInspectAt[1].y, MaxKinds));
}

void HearChosen(tree.TreeChosen c)
{
    if ((c.buttons & 1) == 0) return;
    if (c.tree == InspectState.picker) {
        tree.TreeItem item = tree.itemOf(c.tree, c.item);
        if ((item.flags & (tree.Branch | tree.Dimmed)) != 0) return;
        cmd.Emit(Request(AddKind, 1, c.key));
        InspectState.picking = 0;
        tree.letGo(InspectState.picker);
        return;
    }
    if (c.tree != InspectState.rows) return;
    InspectState.selPlace = c.item + 1;
    InspectState.selKey = c.key;
    uint4 act = acts[min(c.item, MaxRows - 1)];
    if (act.x == ActEntity) cmd.Emit(Request(PickEntity, 1, act.y));
    else if (act.x == ActPlan) cmd.Emit(Request(PickPlan, 1, act.y));
}

void HearButtons()
{
    Entity clicked = ui.PointerState.clicked;
    if ((ui.PointerState.buttons & 1) == 0 || !has<InspectButton>(clicked)) return;
    uint verb = get<InspectButton>(clicked).verb;
    if (verb == AddVerb) {
        uint next = InspectState.picking != 0 ? 0 : 1;
        InspectState.picking = next;
        if (next != 0) tree.takeKeys(InspectState.picker);
        else tree.letGo(InspectState.picker);
        return;
    }
    uint key = 0;
    if (verb == Watch || verb == RunTo) key = ideInspectAt.count > 0 ? ideInspectAt[0].w : 0;
    if (verb == ShowHistory) {
        uint place = InspectState.selPlace;
        uint4 act = place != 0 ? acts[place - 1] : uint4(0);
        if (act.x != ActField && act.x != ActValue) return;
        key = act.x == ActValue ? act.y | SingletonValue : act.y;
    }
    if (verb == RemoveKind) {
        uint place = InspectState.selPlace;
        uint4 act = place != 0 ? acts[place - 1] : uint4(0);
        if (act.x != ActKind) return;
        key = act.y;
    }
    cmd.Emit(Request(verb, 1, key));
}

void HearFieldEdit(numbers.Changed c)
{
    uint place = InspectState.selPlace;
    if (place == 0) return;
    bool ours = false;
    for (uint k = 0; k < 4; k++) if (c.field == InspectState.fields[k]) ours = true;
    if (!ours) return;
    uint4 act = acts[place - 1];
    if (act.x != ActField) return;
    uint scalar = act.w & 255;
    uint4 words = uint4(0);
    for (uint k = 0; k < min(act.z, 4); k++) {
        float v = get<numbers.Number>(InspectState.fields[k]).value;
        if (scalar == FieldInt) words[k] = asuint(int(round(v)));
        else if (scalar == FieldUInt) words[k] = uint(max(round(v), 0));
        else words[k] = asuint(v);
    }
    InspectState.editCount++;
    InspectState.editMeta = uint3(act.y, act.z, c.done);
    InspectState.editWords = words;
    cmd.Emit(Request(SetField, 1, act.y));
}

void UpdatePanel()
{
    uint flags = ideInspectAt.count > 0 ? ideInspectAt[0].z : 0;
    bool shows = (flags & FlagShows) != 0;
    bool editing = shows && (flags & FlagEntity) != 0 && (flags & FlagEditable) != 0;
    if (!editing) InspectState.picking = 0;
    cmd.Set(Body, ui.Hidden, !shows);
    cmd.Set(Actions, ui.Hidden, !editing);
    cmd.Set(PickerBox, ui.Hidden, !editing || InspectState.picking == 0);
    cmd.Set(TreeBox, ui.Hidden, !shows || InspectState.picking != 0);

    text.Text* t = at<text.Text>(Title);
    text.textClear(*t);
    for (uint i = 0; i < 48 && (i >> 4) < ideInspectTitle.count; i++) {
        uint4 row = ideInspectTitle[i >> 4];
        uint c = (row[(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF;
        if (c == 0) break;
        text.textAddChar(*t, c);
    }
}

void UpdateButtons(Entity e, in InspectButton b)
{
    uint flags = ideInspectAt.count > 0 ? ideInspectAt[0].z : 0;
    uint place = InspectState.selPlace;
    uint4 act = place != 0 ? acts[place - 1] : uint4(0);
    bool shows = (flags & FlagShows) != 0;
    bool entity = shows && (flags & FlagEntity) != 0 && (flags & FlagEditable) != 0;
    uint verb = b.verb;
    bool vis = verb == Watch ? shows && (flags & FlagWatchable) != 0
        : verb == RunTo ? shows && (flags & FlagPass) != 0
        : verb == ShowHistory ? shows && (act.x == ActField || act.x == ActValue)
        : verb == RemoveKind ? entity && act.x == ActKind
        : verb == Unparent ? entity && (flags & FlagParent) != 0
        : entity;
    bool lit = (verb == Watch && (flags & FlagWatched) != 0)
        || (verb == ParentPick && (flags & FlagParentPick) != 0)
        || (verb == AddVerb && InspectState.picking != 0);
    cmd.Set(e, ui.Hidden, !vis);
    cmd.Set(e, ui.Selected, lit);
    if (verb == Watch) text.setText(e, lit ? "Watching" : "Watch");
    else if (verb == ParentPick) text.setText(e, lit ? "Pick parent" : "Parent…");
}

void BindField()
{
    uint flags = ideInspectAt.count > 0 ? ideInspectAt[0].z : 0;
    uint place = InspectState.selPlace;
    uint4 act = place != 0 ? acts[place - 1] : uint4(0);
    bool edits = (flags & FlagShows) != 0 && (flags & FlagEditable) != 0 && InspectState.picking == 0
        && act.x == ActField && (act.w & FieldEditable) != 0;
    cmd.Set(FieldStrip, ui.Hidden, !edits);
    if (!edits) { InspectState.boundKey = 0; return; }

    uint count = clamp(act.z, 1, 4);
    uint scalar = act.w & 255;
    bool fresh = InspectState.boundKey != InspectState.selKey;
    if (fresh) InspectState.boundKey = InspectState.selKey;
    float4 raw = nums[place - 1];
    for (uint k = 0; k < 4; k++) {
        Entity f = InspectState.fields[k];
        cmd.Set(f, ui.Hidden, k >= count);
        if (k >= count) continue;
        bool busy = ui.Focus.widget == f || numbers.NumberState.dragged == f;
        if (!fresh && busy) continue;
        numbers.Number* n = at<numbers.Number>(f);
        if (scalar == FieldInt) { n->decimals = 0; n->step = 1; n->minimum = -2147483648; n->maximum = 2147483647; n->value = float(asint(raw[k])); }
        else if (scalar == FieldUInt) { n->decimals = 0; n->step = 1; n->minimum = 0; n->maximum = 4294967295; n->value = float(asuint(raw[k])); }
        else { n->decimals = 3; n->step = 0.01; n->minimum = -1e30; n->maximum = 1e30; n->value = raw[k]; }
    }

    tree.TreeItem item = tree.itemOf(InspectState.rows, place - 1);
    text.Text* label = at<text.Text>(FieldLabel);
    text.textClear(*label);
    for (uint i = 0; i < 48; i++) {
        uint4 q = item.name[i >> 4];
        uint c = (q[(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF;
        if (c == 0 || c == ':') break;
        text.textAddChar(*label, c);
    }
}

void Acknowledge()
{
    ideInspectAck[0] = uint4(InspectState.sentRows, InspectState.sentKinds, 0, 0);
    ideFieldEdit[0] = uint4(InspectState.editCount, InspectState.editMeta.x, InspectState.editMeta.y, InspectState.editMeta.z);
    ideFieldEdit[1] = InspectState.editWords;
}
