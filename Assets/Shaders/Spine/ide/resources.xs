module ide.resources;
use engine.input;
use engine.text;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_press;
use ui.ui2d_click;
use ui.ui2d_theme;
use ui.ui2d_tree;
use ide.requests;
use ide.words;
use ide.layout;
use ide.world;
use ide.inspect;

// The RESOURCES panel (Docs/engine.md step 7): the open stack's plan on ui.ui2d_tree, in the RESOURCES tab of the IDE's
// dock. The host only sends rows (`ideResourceRows`, what each does in `ideResourceActs`, numbered by `ideResourceAt`):
// while a Spine world runs, its gauges (how many entities live, and each cap as used against what there is, in the
// warning colour near full, the bad one when full); every resource with its kind and size; every pass. A left click on a
// pass or resource asks to pick it for INSPECT (IdeRequestPickPlan, its number + 1), which also puts the code's caret on it;
// a right or middle click on a resource DATA can show, or WATCH in the head for the one selected, asks to watch its live
// GPU data in DATA, or to stop (IdeRequestWatch).

const uint IdeResourcesRank = 3u;
public const uint IdeResourcesTree = 5u;

inbox TreeItem ideResourceRows[256];
inbox uint4 ideResourceActs[256];
/// (the rows' number, how many, 0, 0).
inbox uint4 ideResourceAt[1];
/// The head's words: 48 characters, four a uint, low byte first.
inbox uint4 ideResourceTitle[3];
/// (the rows' number taken + 1, 0, 0, 0).
outbox uint4 ideResourcesAck[1];

public tag IdeResourcesWatch;

system ide_resources_build
    after ide_layout_build
    once
{
    list Entity parts[4];    // the panel, the head's words, WATCH, its words
    list uint focus[1];      // who had the keys last frame
    list Entity tree[1];
    list uint4 acts[256];
    list uint sent[1];
    list uint copy[1];
    list uint sel[2];        // the selected row's place + 1, its key
    list uint built[1];
    if (built[0] != 0u || ide_layout_build.built[0] == 0u) return;
    built[0] = 1u;

    Entity tab = ide_layout_build.tabs[IdeSlotResources];
    let root = spawn;
    add child root to tab;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeResourcesRank, flags: 0u) to root;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to root;
    add UiFill(colour: uiColour(UiThemeSurface), radius: 0.0) to root;
    add DrawOrder(21u) to root;
    parts[0] = root;

    let bar = spawn;
    add child bar to root;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeResourcesRank, flags: 0u) to bar;
    add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoHeight, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
        padding: 6.0, spacing: UiPanelPad, rowSpacing: 0.0, skew: 0.0) to bar;
    let button = spawn;
    add child button to bar;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeResourcesRank + 1u, flags: UiFlagTakesInput | UiFlagHidden) to button;
    add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignCenter, cross: UiAlignCenter, columns: 0u,
        padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to button;
    add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: UiControlRadius, border: uiColour(UiThemeEdgeSubtle), borderWidth: 1.0) to button;
    add UiTakesInput to button;
    add IdeResourcesWatch to button;
    add DrawOrder(22u) to button;
    let words = spawn;
    add child words to button;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to words;
    add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeText)) to words;
    add DrawOrder(23u) to words;
    let label = spawn;
    add child label to bar;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeResourcesRank, flags: 0u) to label;
    add TextLine(count: 0u, size: UiEmCaption, colour: uiColour(UiThemeTextDim)) to label;
    add DrawOrder(23u) to label;
    parts[1] = label;
    parts[2] = button;
    parts[3] = words;

    let rule = spawn;
    add child rule to root;
    add UiNode(box: uiCentred(float2(16.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to rule;
    add UiFill(colour: uiColour(UiThemeEdgeSubtle), radius: 0.0) to rule;
    add IdeWorldRule to rule;
    add DrawOrder(22u) to rule;

    let rows = spawn;
    add child rows to root;
    add UiNode(box: uiCentred(float2(16.0, 16.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeResourcesRank, flags: UiFlagTakesInput | UiFlagClips) to rows;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 6.0, spacing: 1.0, rowSpacing: 0.0, skew: 0.0) to rows;
    add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to rows;
    add UiTakesInput to rows;
    add TreeRoot(which: IdeResourcesTree, rowHeight: UiRowHeight, indent: 16.0, em: UiEmLabel, count: 0u, revision: 0u, order: 22u,
        paged: 0u, first: 0u, total: 0u, seekKey: 0u, seekPlace: 0u) to rows;
    tree[0] = rows;
}

system ide_resources_take
    after ide_resources_build
    once
{
    ide_resources_build.copy[0] = 0u;
    if (ide_resources_build.built[0] == 0u || ideResourceAt.count < 1u) return;
    uint4 rows = ideResourceAt[0];
    if (rows.x + 1u != ide_resources_build.sent[0] && ideResourceRows.count >= rows.y && ideResourceActs.count >= rows.y) {
        ide_resources_build.sent[0] = rows.x + 1u;
        ide_resources_build.copy[0] = 1u;
    }
}

system ide_resources_copy
    after ide_resources_take
    when ide_resources_build.copy[0] != 0u
    each slot < 256
{
    if (slot >= ideResourceRows.count) return;
    uiTreeItems[ui2dTreeItemAt(IdeResourcesTree, slot)] = ideResourceRows[slot];
    ide_resources_build.acts[slot] = ideResourceActs[slot];
}

system ide_resources_bump
    after ide_resources_copy
    when ide_resources_build.copy[0] != 0u
    once
{
    Entity tree = ide_resources_build.tree[0];
    if (!has<TreeRoot>(tree)) return;
    uint count = min(ideResourceAt[0].y, 256u);
    TreeRoot* t = at<TreeRoot>(tree);
    t->count = count;
    t->revision = t->revision + 1u;
    uint found = 0u;
    for (uint i = 0u; i < count; i++) if (ideResourceRows[i].key == ide_resources_build.sel[1]) found = i + 1u;
    ide_resources_build.sel[0] = found;
}

// A pass or resource picked with a left click (or Enter) is asked to be INSPECT's; a right or middle click on one DATA
// can show asks to watch it.
system ide_resources_chosen
    after ui2d_tree_keys, ide_requests
    each event c of TreeChosen
{
    if (c.tree.id != ide_resources_build.tree[0].id) return;
    ide_resources_build.sel[0] = c.item + 1u;
    ide_resources_build.sel[1] = c.key;
    uint4 act = ide_resources_build.acts[min(c.item, 255u)];
    if (act.x != IdeActPlan) return;
    bool left = (c.buttons & 1u) != 0u;
    if (!left && (act.z & IdeThingWatchable) == 0u) return;
    uint n;
    InterlockedAdd(ide_requests.count[0], 1u, n);
    ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, left ? IdeRequestPickPlan : IdeRequestWatch, 1u, act.y);
}

system ide_resources_watch
    after ide_resources_chosen
    each event c of UiClicked
{
    if (!has<IdeResourcesWatch>(c.entity) || (c.buttons & 1u) == 0u) return;
    uint place = ide_resources_build.sel[0];
    uint4 act = place != 0u ? ide_resources_build.acts[place - 1u] : uint4(0u, 0u, 0u, 0u);
    if (act.x != IdeActPlan || (act.z & IdeThingWatchable) == 0u) return;
    uint n;
    InterlockedAdd(ide_requests.count[0], 1u, n);
    ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, IdeRequestWatch, 1u, act.y);
}

system ide_resources_send
    after ide_resources_take
    once
{
    ideResourcesAck[0] = uint4(ide_resources_build.sent[0], 0u, 0u, 0u);
}

// The panel in the theme's colours: the head's words, and WATCH while the row selected can be watched (lit while it is).
system ide_resources_paint
    after ui2d_theme_take, ide_resources_watch
    once
{
    if (ide_resources_build.built[0] == 0u) return;
    at<UiFill>(ide_resources_build.parts[0])->colour = uiColour(UiThemeSurface);
    uint focus = ideState(ideGame[0], ideGame.count).focus;
    if (focus == IdeFocusText && ide_resources_build.focus[0] != IdeFocusText) ui2dTreeLetGo(ide_resources_build.tree[0]);
    ide_resources_build.focus[0] = focus;
    Entity label = ide_resources_build.parts[1], button = ide_resources_build.parts[2], words = ide_resources_build.parts[3];
    TextLine t = get<TextLine>(label);
    textClear(t);
    if (ideResourceTitle.count >= 3u) for (uint i = 0u; i < 3u; i++) ideSetText(t, ideResourceTitle[i]);
    t.colour = uiColour(UiThemeTextDim);
    *at<TextLine>(label) = t;
    at<UiNode>(label)->box = uiTextBox(t);

    uint place = ide_resources_build.sel[0];
    uint4 act = place != 0u ? ide_resources_build.acts[place - 1u] : uint4(0u, 0u, 0u, 0u);
    bool tab = (get<UiNode>(ide_resources_build.parts[0]).flags & UiFlagHidden) == 0u;
    bool shows = tab && act.x == IdeActPlan && (act.z & IdeThingWatchable) != 0u;
    bool lit = shows && (act.z & IdeThingWatched) != 0u;
    UiNode* bn = at<UiNode>(button);
    bn->flags = shows ? bn->flags & ~UiFlagHidden : bn->flags | UiFlagHidden;
    bool hov = has<UiHovered>(button), prs = has<UiPressed>(button);
    TextLine b = get<TextLine>(words);
    textClear(b);
    ideSetText(b, lit ? IdeTextWatching : IdeTextWatchIt);
    b.colour = uiControlTextColour(lit, true);
    *at<TextLine>(words) = b;
    UiNode* wn = at<UiNode>(words);
    wn->box = uiTextBox(b);
    wn->flags = shows ? wn->flags & ~UiFlagHidden : wn->flags | UiFlagHidden;
    bn->box = uiControlBox(b);
    UiFill* bf = at<UiFill>(button);
    bf->colour = uiQuietColour(prs, hov, lit, true);
    bf->border = lit ? float4(0.0, 0.0, 0.0, 0.0) : uiColour(hov || prs ? UiThemeEdge : UiThemeEdgeSubtle);
    bf->borderWidth = lit ? 0.0 : 1.0;
}
