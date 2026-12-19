module ide.inspect;
use engine.input;
use engine.text;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_press;
use ui.ui2d_click;
use ui.ui2d_theme;
use ui.ui2d_tree;
use ui.ui2d_field;
use ide.requests;
use ide.words;
use ide.layout;
use ide.world;

// The INSPECT panel (Docs/engine.md step 7): what is picked, on ui.ui2d_tree, in the INSPECT tab of the IDE's dock, over
// the slot where the host still draws the code's problems and values. The host only sends rows (`ideInspectRows`, with
// what each does in `ideInspectActs` and a field's numbers in `ideInspectNums`, numbered by `ideInspectAt`): a pass or
// resource of the plan (what it is, who writes and reads it, its timing), or the entity picked in the game's Spine world
// (its id and revision, the others drawn at the pixel, its tags, each component with its fields' values, its parent and
// children, its relations). A left click on a pass, resource or entity row asks to pick it (IdeRequestPickPlan,
// IdeRequestPickEntity). The head's WATCH and RUN TO ask for the pass or resource shown.
//
// An entity is edited here, every edit a world edit the host makes (SpineEdit: undone, redone and saved with the scene
// like any): a field row selected shows its numbers in a ui.ui2d_field under the tree, scrubbed or typed into
// (IdeRequestSetField, the numbers in `ideFieldEdit`); + ADD opens, in the rows' place, a picker of the world's components and tags (the host's
// `ideKinds`, typed into to filter) that adds the one chosen (IdeRequestAddKind); REMOVE takes the component or tag
// selected off (IdeRequestRemoveKind); + CHILD spawns a child of it, DUPLICATE and DELETE copy or delete it with its subtree;
// PARENT... makes the next entity picked (in WORLD, or a row here) its parent (IdeRequestParentPick, again to give up), and
// UNPARENT makes it a root.

const uint IdeInspectRank = 3u;
/// INSPECT's trees among the IDE world's (ui.ui2d_tree's TreeRoot.which).
public const uint IdeInspectTree = 3u, IdeKindsTree = 4u;
const uint IdeInspectMost = 256u;

inbox TreeItem ideInspectRows[256];
inbox uint4 ideInspectActs[256];
inbox float4 ideInspectNums[256];
/// (the rows' number, how many, IdeInspect* flags, the pass or resource shown's number + 1), (the kinds' number, how
/// many, 0, 0).
inbox uint4 ideInspectAt[2];
/// The head's words: 48 characters, four a uint, low byte first.
inbox uint4 ideInspectTitle[3];
/// The components and tags an entity may wear, as the picker's rows: each kind's key its number + 1.
inbox TreeItem ideKinds[256];

/// (the rows' number taken + 1, the kinds' + 1, 0, 0).
outbox uint4 ideInspectAck[1];
/// The newest field edit: (its ask's number, the field's number, how many numbers, 1 when done), then the numbers.
outbox uint4 ideFieldEdit[2];

/// Something is shown; the resource shown can be watched, is watched; a pass is shown; an entity is; it has a parent;
/// PARENT... waits for one; the world takes edits.
public const uint IdeInspectShows = 1u, IdeInspectWatchable = 2u, IdeInspectWatched = 4u, IdeInspectPass = 8u,
    IdeInspectEntity = 16u, IdeInspectParent = 32u, IdeInspectParentPick = 64u, IdeInspectEditable = 128u;

/// + ADD's verb: the panel's own (it opens the picker), never asked.
const uint IdeInspectAddVerb = 1000u;

/// A head button and the verb it asks; its words.
public component IdeInspectButton { uint verb; }
component IdeInspectWords { uint verb; }

public const uint4 IdeTextWatchIt = uint4(0x43544157u, 0x00000048u, 0x00000000u, 0x00000000u);      // "WATCH"
public const uint4 IdeTextWatching = uint4(0x43544157u, 0x474E4948u, 0x00000000u, 0x00000000u);     // "WATCHING"
const uint4 IdeTextRunTo = uint4(0x204E5552u, 0x00004F54u, 0x00000000u, 0x00000000u);        // "RUN TO"
const uint4 IdeTextAdd = uint4(0x4441202Bu, 0x00000044u, 0x00000000u, 0x00000000u);          // "+ ADD"
const uint4 IdeTextDropKind = uint4(0x4F4D4552u, 0x00004556u, 0x00000000u, 0x00000000u);       // "REMOVE"
const uint4 IdeTextChild = uint4(0x4843202Bu, 0x00444C49u, 0x00000000u, 0x00000000u);        // "+ CHILD"
const uint4 IdeTextDuplicate = uint4(0x4C505544u, 0x54414349u, 0x00000045u, 0x00000000u);    // "DUPLICATE"
const uint4 IdeTextDeleteIt = uint4(0x454C4544u, 0x00004554u, 0x00000000u, 0x00000000u);       // "DELETE"
const uint4 IdeTextParent = uint4(0x45524150u, 0x2E2E544Eu, 0x0000002Eu, 0x00000000u);       // "PARENT..."
const uint4 IdeTextPickParent = uint4(0x4B434950u, 0x52415020u, 0x00544E45u, 0x00000000u);   // "PICK PARENT"
const uint4 IdeTextUnparent = uint4(0x41504E55u, 0x544E4552u, 0x00000000u, 0x00000000u);     // "UNPARENT"

uint4 ideInspectWords(uint verb, bool lit)
{
    if (verb == IdeRequestWatch) return lit ? IdeTextWatching : IdeTextWatchIt;
    if (verb == IdeRequestRunTo) return IdeTextRunTo;
    if (verb == IdeInspectAddVerb) return IdeTextAdd;
    if (verb == IdeRequestRemoveKind) return IdeTextDropKind;
    if (verb == IdeRequestSpawn) return IdeTextChild;
    if (verb == IdeRequestDuplicate) return IdeTextDuplicate;
    if (verb == IdeRequestDelete) return IdeTextDeleteIt;
    if (verb == IdeRequestParentPick) return lit ? IdeTextPickParent : IdeTextParent;
    return IdeTextUnparent;
}

/// The head buttons' verbs: the head's two, then the entity bar's.
uint ideInspectVerb(uint k)
{
    uint verbs[9] = { IdeRequestWatch, IdeRequestRunTo, IdeInspectAddVerb, IdeRequestRemoveKind, IdeRequestSpawn, IdeRequestDuplicate,
        IdeRequestDelete, IdeRequestParentPick, IdeRequestUnparent };
    return verbs[min(k, 8u)];
}

void ideInspectShow(Entity e, bool shows)
{
    UiNode* n = at<UiNode>(e);
    n->flags = shows ? n->flags & ~UiFlagHidden : n->flags | UiFlagHidden;
}

// The panel, once, in the INSPECT tab: the body (the head, the entity's bar, the picker, the tree, the field) over the
// host's slot. parts: the body, the head's words, the entity's bar, the picker, the tree, the field's strip, the field,
// the strip's words, the panel, the head, its rule.
system ide_inspect_build
    after ide_layout_build
    once
{
    list Entity parts[11];
    list uint edits[1];      // 1 while the field's strip shows
    list uint4 acts[256];
    list float4 nums[256];
    list uint sent[2];       // the numbers of the rows and the kinds last taken, + 1
    list uint copy[2];       // 1 the frame a new one is copied in
    list uint sel[2];        // the selected row's place + 1 (0: none), its key
    list uint bound[1];      // the key of the field row the field shows
    list uint picking[1];    // 1 while the picker shows
    list uint focus[1];      // who had the keys last frame
    list uint4 edit[2];      // what ideFieldEdit says
    list uint built[1];
    if (built[0] != 0u || ide_layout_build.built[0] == 0u) return;
    built[0] = 1u;

    Entity tab = ide_layout_build.tabs[IdeSlotInspect];
    let root = spawn;
    add child root to tab;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeInspectRank, flags: 0u) to root;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to root;
    parts[8] = root;

    let body = spawn;
    add child body to root;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeInspectRank, flags: UiFlagHidden) to body;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to body;
    add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 3.0, flags: 0u) to body;
    add UiFill(colour: uiColour(UiThemeSurface), radius: 0.0) to body;
    add DrawOrder(21u) to body;
    parts[0] = body;

    let head = spawn;
    add child head to body;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeInspectRank, flags: 0u) to head;
    add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoHeight, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
        padding: 6.0, spacing: UiControlGap, rowSpacing: 0.0, skew: 0.0) to head;
    let title = spawn;
    add child title to head;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeInspectRank, flags: 0u) to title;
    add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeAccent)) to title;
    add DrawOrder(23u) to title;
    parts[1] = title;
    parts[9] = head;
    let actions = spawn;
    add child actions to body;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeInspectRank, flags: 0u) to actions;
    add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoHeight, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
        padding: 6.0, spacing: UiControlGap, rowSpacing: 0.0, skew: 0.0) to actions;
    parts[2] = actions;
    for (uint k = 0u; k < 9u; k++) {
        uint verb = ideInspectVerb(k);
        let button = spawn;
        if (k < 2u) { add child button to head; } else { add child button to actions; }
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeInspectRank + 1u, flags: UiFlagTakesInput | UiFlagHidden) to button;
        add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignCenter, cross: UiAlignCenter, columns: 0u,
            padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to button;
        add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: UiControlRadius, border: uiColour(UiThemeEdgeSubtle), borderWidth: 1.0) to button;
        add UiTakesInput to button;
        add IdeInspectButton(verb: verb) to button;
        add DrawOrder(22u) to button;
        let words = spawn;
        add child words to button;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to words;
        add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeText)) to words;
        add IdeInspectWords(verb: verb) to words;
        add DrawOrder(23u) to words;
    }

    let rule = spawn;
    add child rule to body;
    add UiNode(box: uiCentred(float2(16.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to rule;
    add UiFill(colour: uiColour(UiThemeEdgeSubtle), radius: 0.0) to rule;
    add IdeWorldRule to rule;
    add DrawOrder(22u) to rule;
    parts[10] = rule;

    for (uint k = 0u; k < 2u; k++) {
        bool picker = k == 0u;
        let tree = spawn;
        add child tree to body;
        add UiNode(box: uiCentred(float2(16.0, 16.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeInspectRank, flags: picker ? UiFlagTakesInput | UiFlagClips | UiFlagHidden : UiFlagTakesInput | UiFlagClips) to tree;
        add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
            padding: 6.0, spacing: 1.0, rowSpacing: 0.0, skew: 0.0) to tree;
        add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to tree;
        add UiTakesInput to tree;
        add TreeRoot(which: picker ? IdeKindsTree : IdeInspectTree, rowHeight: UiRowHeight, indent: 16.0, em: UiEmLabel, count: 0u, revision: 0u, order: 22u,
            paged: 0u, first: 0u, total: 0u, seekKey: 0u, seekPlace: 0u) to tree;
        if (picker) { add UiFill(colour: uiColour(UiThemeInset), radius: 0.0, border: uiColour(UiThemeEdgeSubtle), borderWidth: 1.0) to tree; add DrawOrder(21u) to tree; }
        parts[3u + k] = tree;
    }

    let strip = spawn;
    add child strip to body;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeInspectRank, flags: UiFlagHidden) to strip;
    add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoHeight, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
        padding: 6.0, spacing: UiControlGap, rowSpacing: 0.0, skew: 0.0) to strip;
    parts[5] = strip;
    let label = spawn;
    add child label to strip;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeInspectRank, flags: 0u) to label;
    add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeTextDim)) to label;
    add DrawOrder(23u) to label;
    parts[7] = label;
    let field = spawn;
    add child field to strip;
    add UiNode(box: uiCentred(float2(64.0, UiControlHeight)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeInspectRank + 1u, flags: 0u) to field;
    add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
        padding: 0.0, spacing: UiControlGap, rowSpacing: 0.0, skew: 0.0) to field;
    add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to field;
    add UiNumberField(count: 1u, scalar: UiFieldFloat, step: 0.01, order: 24u) to field;
    parts[6] = field;

    let slot = spawn;
    add child slot to root;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to slot;
    add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to slot;
    add IdeSlot(which: IdeSlotInspect) to slot;
}

// The host's rows and kinds, when new ones come: copied into the trees' parts of the pool, then the trees told.
system ide_inspect_take
    after ide_inspect_build
    once
{
    ide_inspect_build.copy[0] = 0u;
    ide_inspect_build.copy[1] = 0u;
    if (ide_inspect_build.built[0] == 0u || ideInspectAt.count < 2u) return;
    uint4 rows = ideInspectAt[0], kinds = ideInspectAt[1];
    if (rows.x + 1u != ide_inspect_build.sent[0] && ideInspectRows.count >= rows.y && ideInspectActs.count >= rows.y && ideInspectNums.count >= rows.y) {
        ide_inspect_build.sent[0] = rows.x + 1u;
        ide_inspect_build.copy[0] = 1u;
    }
    if (kinds.x + 1u != ide_inspect_build.sent[1] && ideKinds.count >= kinds.y) {
        ide_inspect_build.sent[1] = kinds.x + 1u;
        ide_inspect_build.copy[1] = 1u;
    }
}

system ide_inspect_copy
    after ide_inspect_take
    when ide_inspect_build.copy[0] + ide_inspect_build.copy[1] != 0u
    each slot < 256
{
    if (ide_inspect_build.copy[0] != 0u && slot < ideInspectRows.count) {
        uiTreeItems[ui2dTreeItemAt(IdeInspectTree, slot)] = ideInspectRows[slot];
        ide_inspect_build.acts[slot] = ideInspectActs[slot];
        ide_inspect_build.nums[slot] = ideInspectNums[slot];
    }
    if (ide_inspect_build.copy[1] != 0u && slot < ideKinds.count) uiTreeItems[ui2dTreeItemAt(IdeKindsTree, slot)] = ideKinds[slot];
}

// The trees told of what came; the selected row found again among the new rows by its key.
system ide_inspect_bump
    after ide_inspect_copy
    when ide_inspect_build.copy[0] + ide_inspect_build.copy[1] != 0u
    once
{
    Entity tree = ide_inspect_build.parts[4], picker = ide_inspect_build.parts[3];
    if (!has<TreeRoot>(tree) || !has<TreeRoot>(picker)) return;
    if (ide_inspect_build.copy[0] != 0u) {
        uint count = min(ideInspectAt[0].y, IdeInspectMost);
        TreeRoot* t = at<TreeRoot>(tree);
        t->count = count;
        t->revision = t->revision + 1u;
        uint found = 0u;
        for (uint i = 0u; i < count; i++) if (ideInspectRows[i].key == ide_inspect_build.sel[1]) found = i + 1u;
        ide_inspect_build.sel[0] = found;
    }
    if (ide_inspect_build.copy[1] != 0u) {
        TreeRoot* t = at<TreeRoot>(picker);
        t->count = min(ideInspectAt[1].y, IdeInspectMost);
        t->revision = t->revision + 1u;
    }
}

// A row picked with a left click (or Enter): a pass, resource or entity asked to be picked; a kind in the picker added.
system ide_inspect_chosen
    after ui2d_tree_keys, ide_requests
    each event c of TreeChosen
{
    if ((c.buttons & 1u) == 0u) return;
    Entity picker = ide_inspect_build.parts[3];
    if (c.tree.id == picker.id) {
        TreeItem t = ui2dTreeItemOf(c.tree, c.item);
        if ((t.flags & (TreeBranch | TreeDimmed)) != 0u) return;
        { uint n; InterlockedAdd(ide_requests.count[0], 1u, n); ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, IdeRequestAddKind, 1u, c.key); }
        ide_inspect_build.picking[0] = 0u;
        ideInspectShow(picker, false);
        ui2dTreeLetGo(picker);
        return;
    }
    if (c.tree.id != ide_inspect_build.parts[4].id) return;
    ide_inspect_build.sel[0] = c.item + 1u;
    ide_inspect_build.sel[1] = c.key;
    uint4 act = ide_inspect_build.acts[min(c.item, IdeInspectMost - 1u)];
    if (act.x == IdeActEntity) { uint n; InterlockedAdd(ide_requests.count[0], 1u, n); ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, IdeRequestPickEntity, 1u, act.y); }
    else if (act.x == IdeActPlan) { uint n; InterlockedAdd(ide_requests.count[0], 1u, n); ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, IdeRequestPickPlan, 1u, act.y); }
}

// A head button: + ADD opens or closes the picker (with the keys, to filter); the rest ask their verb, about what is
// shown (WATCH, RUN TO: its number + 1) or the component or tag selected (REMOVE: its kind's number + 1).
system ide_inspect_clicked
    after ide_inspect_chosen
    each event c of UiClicked
{
    if (!has<IdeInspectButton>(c.entity) || (c.buttons & 1u) == 0u) return;
    uint verb = get<IdeInspectButton>(c.entity).verb;
    if (verb == IdeInspectAddVerb) {
        uint shows = ide_inspect_build.picking[0] != 0u ? 0u : 1u;
        ide_inspect_build.picking[0] = shows;
        Entity picker = ide_inspect_build.parts[3];
        ideInspectShow(picker, shows != 0u);
        if (shows != 0u) ui2dTreeTakeKeys(picker); else ui2dTreeLetGo(picker);
        return;
    }
    uint key = 0u;
    if (verb == IdeRequestWatch || verb == IdeRequestRunTo) key = ideInspectAt[0].w;
    if (verb == IdeRequestRemoveKind) {
        uint place = ide_inspect_build.sel[0];
        uint4 act = place != 0u ? ide_inspect_build.acts[place - 1u] : uint4(0u, 0u, 0u, 0u);
        if (act.x != IdeActKind) return;
        key = act.y;
    }
    { uint n; InterlockedAdd(ide_requests.count[0], 1u, n); ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, verb, 1u, key); }
}

// The field under the tree follows the field row selected: its numbers, unless the user is at them.
system ide_inspect_field
    after ide_inspect_bump, ide_inspect_clicked, ui2d_field_words
    once
{
    if (ide_inspect_build.built[0] == 0u) return;
    Entity field = ide_inspect_build.parts[6];
    if (!has<UiNumberField>(field)) return;
    uint place = ide_inspect_build.sel[0];
    uint4 act = place != 0u ? ide_inspect_build.acts[place - 1u] : uint4(0u, 0u, 0u, 0u);
    uint flags = ideInspectAt.count > 0u ? ideInspectAt[0].z : 0u;
    bool edits = act.x == IdeActField && (act.w & IdeFieldEditable) != 0u && (flags & IdeInspectEditable) != 0u;
    ide_inspect_build.edits[0] = edits ? 1u : 0u;
    if (!edits) { ide_inspect_build.bound[0] = 0u; return; }
    UiNumberField* f = at<UiNumberField>(field);
    bool fresh = ide_inspect_build.bound[0] != ide_inspect_build.sel[1];
    if (fresh) { f->typing = 0u; f->held = 0u; f->moved = 0u; f->quiet = 1000u; ide_inspect_build.bound[0] = ide_inspect_build.sel[1]; }
    if (fresh || !ui2dFieldBusy(field)) {
        f->value = ide_inspect_build.nums[place - 1u];
        f->count = clamp(act.z, 1u, UiFieldMost);
        f->scalar = act.w & 255u;
        f->step = 0.1;
    }
    // The strip's words: the row's name up to its ":".
    TreeItem t = ui2dTreeItemOf(ide_inspect_build.parts[4], place - 1u);
    Entity label = ide_inspect_build.parts[7];
    TextLine w = get<TextLine>(label);
    textClear(w);
    for (uint i = 0u; i < 48u; i++) {
        uint4 q = i < 16u ? t.name0 : i < 32u ? t.name1 : t.name2;
        uint c = (q[(i & 15u) >> 2] >> ((i & 3u) * 8u)) & 0xFFu;
        if (c == 0u || c == 58u) break;
        textPut(w, c);
    }
    w.colour = uiColour(UiThemeTextDim);
    *at<TextLine>(label) = w;
    at<UiNode>(label)->box = uiTextBox(w);
}

// A field changed by the user: its numbers written for the host, and asked to be set (the field's number with it).
system ide_inspect_edit
    after ide_inspect_field, ide_requests
    each event c of UiFieldChanged
{
    uint place = ide_inspect_build.sel[0];
    if (c.field.id != ide_inspect_build.parts[6].id || place == 0u) return;
    uint4 act = ide_inspect_build.acts[place - 1u];
    if (act.x != IdeActField) return;
    uint n;
    InterlockedAdd(ide_requests.count[0], 1u, n);
    ide_inspect_build.edit[0] = uint4(n + 1u, act.y, act.z, c.done);
    ide_inspect_build.edit[1] = asuint(c.value);
    ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, IdeRequestSetField, 1u, act.y);
}

system ide_inspect_send
    after ide_inspect_edit
    once
{
    ideInspectAck[0] = uint4(ide_inspect_build.sent[0], ide_inspect_build.sent[1], 0u, 0u);
    ideFieldEdit[0] = ide_inspect_build.edit[0];
    ideFieldEdit[1] = ide_inspect_build.edit[1];
}

// The panel in the theme's colours: the body shown while something is, its head's words, the entity's bar while an
// entity is and the world takes edits; when the code takes the keys, the trees let go of them.
system ide_inspect_paint
    after ui2d_theme_take, ide_inspect_field
    once
{
    if (ide_inspect_build.built[0] == 0u) return;
    uint flags = ideInspectAt.count > 0u ? ideInspectAt[0].z : 0u;
    // The dock hides the panel while its tab is behind another: then every part is hidden too.
    bool tab = (get<UiNode>(ide_inspect_build.parts[8]).flags & UiFlagHidden) == 0u;
    bool body = tab && (flags & IdeInspectShows) != 0u;
    bool editing = body && (flags & IdeInspectEntity) != 0u && (flags & IdeInspectEditable) != 0u;
    if (!editing) ide_inspect_build.picking[0] = 0u;
    bool strip = body && ide_inspect_build.edits[0] != 0u && ide_inspect_build.picking[0] == 0u;
    ideInspectShow(ide_inspect_build.parts[0], body);
    ideInspectShow(ide_inspect_build.parts[1], body);
    ideInspectShow(ide_inspect_build.parts[9], body);
    ideInspectShow(ide_inspect_build.parts[10], body);
    ideInspectShow(ide_inspect_build.parts[2], editing);
    ideInspectShow(ide_inspect_build.parts[3], editing && ide_inspect_build.picking[0] != 0u);
    // The picker takes the rows' place while it is open: the panel is too short for both.
    ideInspectShow(ide_inspect_build.parts[4], body && ide_inspect_build.picking[0] == 0u);
    ideInspectShow(ide_inspect_build.parts[5], strip);
    ideInspectShow(ide_inspect_build.parts[6], strip);
    ideInspectShow(ide_inspect_build.parts[7], strip);
    at<UiFill>(ide_inspect_build.parts[0])->colour = uiColour(UiThemeSurface);
    UiFill* pf = at<UiFill>(ide_inspect_build.parts[3]);
    pf->colour = uiColour(UiThemeInset);
    pf->border = uiColour(UiThemeEdgeSubtle);
    uint focus = ideState(ideGame[0], ideGame.count).focus;
    if (focus == IdeFocusText && ide_inspect_build.focus[0] != IdeFocusText) { ui2dTreeLetGo(ide_inspect_build.parts[3]); ui2dTreeLetGo(ide_inspect_build.parts[4]); }
    ide_inspect_build.focus[0] = focus;

    Entity title = ide_inspect_build.parts[1];
    TextLine t = get<TextLine>(title);
    textClear(t);
    if (ideInspectTitle.count >= 3u) for (uint i = 0u; i < 3u; i++) ideSetText(t, ideInspectTitle[i]);
    t.colour = uiColour(UiThemeAccent);
    *at<TextLine>(title) = t;
    at<UiNode>(title)->box = uiTextBox(t);
}

// Each head button: shown when it can do anything about what is shown, lit while it is on, in the theme's colours.
system ide_inspect_buttons
    after ide_inspect_paint
    each entity w (in IdeInspectWords iw, inout TextLine t, inout UiNode n)
{
    uint flags = ideInspectAt.count > 0u ? ideInspectAt[0].z : 0u;
    uint place = ide_inspect_build.sel[0];
    uint4 act = place != 0u ? ide_inspect_build.acts[place - 1u] : uint4(0u, 0u, 0u, 0u);
    uint verb = iw.verb;
    bool tab = (get<UiNode>(ide_inspect_build.parts[8]).flags & UiFlagHidden) == 0u;
    bool body = tab && (flags & IdeInspectShows) != 0u;
    bool entity = body && (flags & IdeInspectEntity) != 0u && (flags & IdeInspectEditable) != 0u;
    bool shows = verb == IdeRequestWatch ? body && (flags & IdeInspectWatchable) != 0u
        : verb == IdeRequestRunTo ? body && (flags & IdeInspectPass) != 0u
        : verb == IdeRequestRemoveKind ? entity && act.x == IdeActKind
        : verb == IdeRequestUnparent ? entity && (flags & IdeInspectParent) != 0u
        : entity;
    bool lit = (verb == IdeRequestWatch && (flags & IdeInspectWatched) != 0u)
        || (verb == IdeRequestParentPick && (flags & IdeInspectParentPick) != 0u)
        || (verb == IdeInspectAddVerb && ide_inspect_build.picking[0] != 0u);
    Entity button = parentOf(w);
    ideInspectShow(button, shows);
    n.flags = shows ? n.flags & ~UiFlagHidden : n.flags | UiFlagHidden;
    textClear(t);
    ideSetText(t, ideInspectWords(verb, lit));
    t.size = UiEmLabel;
    t.colour = uiControlTextColour(lit, true);
    n.box = uiTextBox(t);
    at<UiNode>(button)->box = uiControlBox(t);
    bool hov = has<UiHovered>(button), prs = has<UiPressed>(button);
    UiFill* bf = at<UiFill>(button);
    bf->colour = uiQuietColour(prs, hov, lit, true);
    bf->border = lit ? float4(0.0, 0.0, 0.0, 0.0) : uiColour(hov || prs ? UiThemeEdge : UiThemeEdgeSubtle);
    bf->borderWidth = lit ? 0.0 : 1.0;
}
