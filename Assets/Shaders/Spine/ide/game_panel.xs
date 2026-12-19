module ide.game_panel;
use engine.text;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_press;
use ui.ui2d_menu;
use ui.ui2d_theme;
use ide.requests;
use ide.words;
use ide.layout;

// The game's panel: the first panel of the shader IDE's own Spine world (Docs/engine.md §1.4, step 3), the content of
// the dock's GAME tab (ide.layout), which sizes it. A column: the look bar (TRIANGLES … COMPARE, FIT … 270), the game's
// viewport (16:9, as big as the tab allows), and the transport (the game's bar of buttons, a track of the ring's reach
// that a press or a drag seeks on, and the readout). The viewport is a slot (IdeSlot): the world lays it out and the
// host puts the game's picture there. The transport keeps its core in view
// (pause and play, STEP, -1 f, -1 s, RUN 10s, REPLAY, RESET, SNAP, BACK) and folds the scene's (EDIT, PLAY, STOP,
// SAVE SCENE) and the world's (SAVE/LOAD WORLD, SAVE TAPE) into ui2d menus; NODE < > show while a paused frame is cut,
// FIXTURE while the stack has fixtures, PLAY <stack> while one waits. A press asks (ide.requests); it never does. The colours
// are the IDE theme's (ui.ui2d_theme), the words ide.words'. A tree spawned once, laid out by ui2d and drawn by
// ui2d_draw.

const float IdePad = UiPanelPad;
const float IdeGap = UiPanelPad;

/// A line of text saying its verb's words (ideWordsOf), or one of IdeSay*.
public component IdeLabel {
    uint verb;
}
/// Subtle vertical hairline divider between button groups in the game panel's toolbars (`tail` hides when optional tail controls are hidden).
public component IdeDivider {
    uint tail;
}
/// Crisp chevron glyph inside a menu button (SCENE, WORLD).
public tag IdeMenuChevron;

/// The panel's nodes, by role (ide_panel_build.ids).
const uint IdeRoot = 0u, IdeLookRow = 1u, IdeViewport = 2u, IdeTransport = 3u, IdeBarRow = 4u, IdeTrack = 5u,
    IdeHead = 6u, IdeReadoutRow = 7u, IdeTrackFill = 8u, IdeIds = 9u;

/// The look bar and the transport's buttons in the order they stand: (verb, row: 1 the look bar, 4 the transport's);
/// a verb 0 is a gap between groups, IdeTextMenuScene and IdeTextMenuWorld a menu.
const uint IdeButtonSlots = 30u;
uint2 ideButtonAt(uint i)
{
    uint2 rows[30] = {
        uint2(IdeRequestTriangles, 1u), uint2(IdeRequestUv, 1u), uint2(IdeRequestInspect, 1u), uint2(IdeRequestUndefined, 1u),
        uint2(IdeRequestValues, 1u), uint2(IdeRequestCost, 1u), uint2(IdeRequestCompare, 1u), uint2(0u, 1u),
        uint2(IdeRequestSizeFit, 1u), uint2(IdeRequestSizeFull, 1u), uint2(IdeRequestSizeHalf, 1u), uint2(IdeRequestSizeQuarter, 1u),
        uint2(IdeRequestToggle, 4u), uint2(IdeRequestStep, 4u), uint2(IdeRequestBackFrame, 4u), uint2(IdeRequestBackSecond, 4u),
        uint2(IdeRequestFast, 4u), uint2(IdeRequestReplay, 4u), uint2(IdeRequestReset, 4u), uint2(0u, 4u),
        uint2(IdeRequestSnap, 4u), uint2(IdeRequestRestore, 4u), uint2(0u, 4u),
        uint2(IdeTextMenuScene, 4u), uint2(IdeTextMenuWorld, 4u), uint2(0u, 4u),
        uint2(IdeRequestNodeBack, 4u), uint2(IdeRequestNodeOn, 4u), uint2(IdeRequestFixture, 4u), uint2(IdeRequestPlayWaiting, 4u) };
    return rows[min(i, IdeButtonSlots - 1u)];
}

/// A menu's items: the scene's, then the world's; 0 past its end.
const uint IdeMenuMost = 4u;
uint ideMenuItem(uint menu, uint k)
{
    uint items[8] = { IdeRequestEdit, IdeRequestPlay, IdeRequestStop, IdeRequestSaveScene,
        IdeRequestSaveWorld, IdeRequestLoadWorld, IdeRequestTape, 0u };
    return items[min((menu == IdeTextMenuScene ? 0u : 4u) + k, 7u)];
}

float2 ideSizeOf(float4 box) { return box.zw - box.xy; }

/// Whether a verb's button stands out of the row: it has nothing to ask as the game stands.
bool ideHides(uint verb, IdeGameState s)
{
    if (verb == IdeRequestPlayWaiting) return (s.flags & IdeGameWaiting) == 0u;
    if (verb == IdeRequestNodeBack || verb == IdeRequestNodeOn) return (s.flags & IdeGameCut) == 0u;
    if (verb == IdeRequestFixture) return (s.flags & IdeGameFixtures) == 0u;
    return false;
}

/// Whether a verb's button is lit: what it turns on is on, or it is the way on (PLAY while paused, PLAY <stack>).
bool ideLit(uint verb, IdeGameState s)
{
    uint looks = s.looks;
    uint sizes = IdeLookSizeFull | IdeLookSizeHalf | IdeLookSizeQuarter;
    if (verb == IdeRequestToggle) return (s.flags & IdeGamePaused) != 0u && ideCan(verb, s);
    if (verb == IdeRequestPlayWaiting) return true;
    if (verb == IdeRequestFixture) return (s.flags & IdeGameFixtureRuns) != 0u;
    if (verb == IdeRequestTriangles) return (looks & IdeLookTriangles) != 0u;
    if (verb == IdeRequestUv) return (looks & IdeLookUv) != 0u;
    if (verb == IdeRequestInspect) return (looks & IdeLookInspect) != 0u;
    if (verb == IdeRequestUndefined) return (looks & IdeLookUndefined) != 0u;
    if (verb == IdeRequestValues) return (looks & IdeLookValues) != 0u;
    if (verb == IdeRequestCost) return (looks & IdeLookCost) != 0u;
    if (verb == IdeRequestCompare) return (looks & IdeLookCompare) != 0u;
    if (verb == IdeRequestSizeFit) return (looks & sizes) == 0u;
    if (verb == IdeRequestSizeFull) return (looks & IdeLookSizeFull) != 0u;
    if (verb == IdeRequestSizeHalf) return (looks & IdeLookSizeHalf) != 0u;
    if (verb == IdeRequestSizeQuarter) return (looks & IdeLookSizeQuarter) != 0u;
    return false;
}

// The tree, once, in the GAME tab. ids: the nodes by role (IdeRoot …).
system ide_panel_build
    after ide_layout_build
    once
{
    list uint ids[9];
    list uint built[1];
    if (built[0] != 0u || ide_layout_build.built[0] == 0u) return;
    built[0] = 1u;

    Entity tab = ide_layout_build.tabs[IdeSlotViewport];
    let root = spawn;
    add child root to tab;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to root;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
        padding: IdePad, spacing: IdeGap, rowSpacing: 0.0, skew: 0.0) to root;
    ids[IdeRoot] = root.id;

    let looks = spawn;
    add child looks to root;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to looks;
    add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoWidth | UiAutoHeight, main: UiAlignStart,
        cross: UiAlignCenter, columns: 0u, padding: 4.0, spacing: 3.0, rowSpacing: 0.0, skew: 0.0) to looks;
    add UiFill(colour: uiColour(UiThemeSurface), radius: 6.0, border: uiColour(UiThemeEdgeSubtle), borderWidth: 1.0) to looks;
    add DrawOrder(1u) to looks;
    ids[IdeLookRow] = looks.id;

    let viewport = spawn;
    add child viewport to root;
    add UiNode(box: uiCentred(float2(16.0, 9.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to viewport;
    add IdeSlot(which: IdeSlotViewport) to viewport;
    ids[IdeViewport] = viewport.id;

    let transport = spawn;
    add child transport to root;
    add UiNode(box: uiCentred(float2(16.0, 0.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to transport;
    add UiContainer(flags: UiIsContainer | UiAutoHeight, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 6.0, spacing: 6.0, rowSpacing: 0.0, skew: 0.0) to transport;
    add UiFill(colour: uiColour(UiThemeSurface), radius: 6.0, border: uiColour(UiThemeEdgeSubtle), borderWidth: 1.0) to transport;
    add DrawOrder(1u) to transport;
    ids[IdeTransport] = transport.id;

    let bar = spawn;
    add child bar to transport;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to bar;
    add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoHeight, main: UiAlignStart,
        cross: UiAlignCenter, columns: 0u, padding: 0.0, spacing: 3.0, rowSpacing: 0.0, skew: 0.0) to bar;
    ids[IdeBarRow] = bar.id;

    uint rank = 1u;
    for (uint i = 0u; i < IdeButtonSlots; i++) {
        uint2 at = ideButtonAt(i);
        Entity row = at.y == 1u ? looks : bar;
        if (at.x == 0u) {
            uint isTail = i == 25u ? 1u : 0u;
            let gap = spawn;
            add child gap to row;
            add UiNode(box: uiCentred(float2(9.0, 14.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to gap;
            add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignCenter, cross: UiAlignCenter, columns: 0u,
                padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to gap;
            let rule = spawn;
            add child rule to gap;
            add UiNode(box: uiCentred(float2(1.0, 14.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to rule;
            add UiFill(colour: uiColour(UiThemeEdgeSubtle), radius: 0.0) to rule;
            add IdeDivider(tail: isTail) to rule;
            add DrawOrder(2u) to rule;
            continue;
        }
        if (at.x == IdeTextMenuScene || at.x == IdeTextMenuWorld) {
            // A menu: its root in the row, sized by its button; its list over the viewport, above the button.
            uint menuRank = rank;
            rank += 2u;
            let menu = spawn;
            add child menu to row;
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: menuRank, flags: 0u) to menu;
            add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoWidth | UiAutoHeight, main: UiAlignStart,
                cross: UiAlignCenter, columns: 0u, padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to menu;
            add UiMenuRoot to menu;

            let head = spawn;
            add child head to menu;
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: menuRank + 1u, flags: UiFlagTakesInput) to head;
            add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignCenter,
                cross: UiAlignCenter, columns: 0u, padding: 0.0, spacing: 3.0, rowSpacing: 0.0, skew: 0.0) to head;
            add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: UiControlRadius) to head;
            add UiTakesInput to head;
            add UiMenuButton to head;
            add UiMenuOwner(target: menu) to head;
            add DrawOrder(2u) to head;
            let headWords = spawn;
            add child headWords to head;
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to headWords;
            add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeText)) to headWords;
            add IdeLabel(verb: at.x) to headWords;
            add DrawOrder(3u) to headWords;
            let chev = spawn;
            add child chev to head;
            add UiNode(box: uiCentred(float2(12.0, 14.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to chev;
            add UiGlyph(kind: UiGlyphChevronUp, colour: uiColour(UiThemeTextDim)) to chev;
            add IdeMenuChevron to chev;
            add DrawOrder(3u) to chev;

            let list = spawn;
            add child list to menu;
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 100u, flags: UiFlagIgnores | UiFlagHidden) to list;
            add UiContainer(flags: UiIsContainer | UiAutoWidth | UiAutoHeight, main: UiAlignStart, cross: UiAlignStretch,
                columns: 0u, padding: UiControlGap, spacing: 2.0, rowSpacing: 0.0, skew: 0.0) to list;
            add UiAnchor(point: float2(0.0, 0.0), pivot: float2(0.0, 1.0), inset: float2(0.0, -UiControlGap), flags: 1u, pad: 0.0) to list;
            add UiFill(colour: uiColour(UiThemeRaised), radius: 6.0, border: uiColour(UiThemeEdge), borderWidth: 1.0) to list;
            add UiMenuList(level: 0u, shown: 0u) to list;
            add UiMenuOwner(target: menu) to list;
            add DrawOrder(60u) to list;
            for (uint k = 0u; k < IdeMenuMost; k++) {
                uint verb = ideMenuItem(at.x, k);
                if (verb == 0u) break;
                let item = spawn;
                add child item to list;
                add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 101u + k, flags: UiFlagTakesInput | UiFlagHidden) to item;
                add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignStart,
                    cross: UiAlignCenter, columns: 0u, padding: UiControlPad, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to item;
                add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: UiControlRadius) to item;
                add UiTakesInput to item;
                add UiMenuItem(value: verb, level: 0u) to item;
                add UiMenuOwner(target: menu) to item;
                add DrawOrder(61u) to item;
                let words = spawn;
                add child words to item;
                add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to words;
                add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeText)) to words;
                add IdeLabel(verb: verb) to words;
                add UiMenuOwner(target: menu) to words;
                add DrawOrder(62u) to words;
            }
            continue;
        }

        uint buttonRank = rank;
        rank += 1u;
        let button = spawn;
        add child button to row;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: buttonRank, flags: UiFlagTakesInput) to button;
        add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignCenter,
            cross: UiAlignCenter, columns: 0u, padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to button;
        add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: UiControlRadius) to button;
        add UiTakesInput to button;
        add Requests(verb: at.x) to button;
        add DrawOrder(2u) to button;
        let words = spawn;
        add child words to button;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to words;
        add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeText)) to words;
        add IdeLabel(verb: at.x) to words;
        add DrawOrder(3u) to words;
    }

    let track = spawn;
    add child track to transport;
    add UiNode(box: uiCentred(float2(16.0, 6.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 60u, flags: UiFlagTakesInput) to track;
    add UiFill(colour: uiColour(UiThemeInset), radius: 3.0, border: uiColour(UiThemeEdgeSubtle), borderWidth: 1.0) to track;
    add UiTakesInput to track;
    add UiDrags to track;
    add Requests(verb: IdeRequestSeek) to track;
    add DrawOrder(2u) to track;
    ids[IdeTrack] = track.id;

    let trackFill = spawn;
    add child trackFill to track;
    add UiNode(box: uiCentred(float2(0.0, 6.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagIgnores) to trackFill;
    add UiFill(colour: uiColour(UiThemeLit), radius: 3.0) to trackFill;
    add DrawOrder(3u) to trackFill;
    ids[IdeTrackFill] = trackFill.id;

    let mark = spawn;
    add child mark to track;
    add UiNode(box: uiCentred(float2(6.0, 14.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagIgnores) to mark;
    add UiFill(colour: uiColour(UiThemeTextBright), radius: 3.0, border: uiColour(UiThemeBackdrop), borderWidth: 1.0) to mark;
    add DrawOrder(4u) to mark;
    ids[IdeHead] = mark.id;

    let readouts = spawn;
    add child readouts to transport;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to readouts;
    add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoHeight, main: UiAlignStart,
        cross: UiAlignCenter, columns: 0u, padding: 0.0, spacing: 12.0, rowSpacing: 0.0, skew: 0.0) to readouts;
    ids[IdeReadoutRow] = readouts.id;
    for (uint r = 0u; r < 2u; r++) {
        let line = spawn;
        add child line to readouts;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to line;
        add TextLine(count: 0u, size: UiEmCaption, colour: uiColour(UiThemeTextDim)) to line;
        add IdeLabel(verb: r == 0u ? IdeTextReadout : IdeTextCut) to line;
        add DrawOrder(3u) to line;
    }
}

// Every frame: the viewport as big as the tab (the dock sizes the root) allows at 16:9 beside last frame's rows, the
// transport as wide as the viewport, the track's head where the clock is along the ring's reach.
system ide_panel_show
    after ide_panel_build, ui2d_theme_take
    once
{
    if (ide_panel_build.built[0] == 0u) return;
    IdeGameState s = ideState(ideGame[0], ideGame.count);
    float2 room = ideSizeOf(get<UiNode>(ide_panel_build.ids[IdeRoot]).box);

    float rows = ideSizeOf(get<UiLaid>(ide_panel_build.ids[IdeLookRow]).box).y
        + ideSizeOf(get<UiLaid>(ide_panel_build.ids[IdeTransport]).box).y;
    float tallest = room.y - IdePad * 2.0 - IdeGap * 2.0 - rows;
    float width = max(min(room.x - IdePad * 2.0, tallest * 16.0 / 9.0), 16.0);
    width = floor(width);
    float height = floor(width * 9.0 / 16.0);
    at<UiNode>(ide_panel_build.ids[IdeViewport])->box = uiCentred(float2(width, height));
    at<UiNode>(ide_panel_build.ids[IdeTransport])->box = uiCentred(float2(width, 0.0));
    UiFill* lf = at<UiFill>(ide_panel_build.ids[IdeLookRow]);
    lf->colour = uiColour(UiThemeSurface);
    lf->border = uiColour(UiThemeEdgeSubtle);
    lf->borderWidth = 1.0;
    UiFill* tf = at<UiFill>(ide_panel_build.ids[IdeTransport]);
    tf->colour = uiColour(UiThemeSurface);
    tf->border = uiColour(UiThemeEdgeSubtle);
    tf->borderWidth = 1.0;

    uint track = ide_panel_build.ids[IdeTrack];
    uint hidden = (s.flags & IdeGameRuns) == 0u ? UiFlagHidden : 0u;
    at<UiNode>(track)->flags = UiFlagTakesInput | hidden;
    float along = 0.0;
    float from = ideReach(s);
    along = saturate((s.time - from) / max(ideSpan(s) - from, 1.0 / 240.0));
    float trackWidth = max(ideSizeOf(get<UiLaid>(track).box).x, 6.0);
    float fillW = max(trackWidth * along, 0.0);
    UiNode* fillNode = at<UiNode>(ide_panel_build.ids[IdeTrackFill]);
    fillNode->box = uiCentred(float2(fillW, 6.0));
    fillNode->position = float2(-trackWidth * 0.5 + fillW * 0.5, 0.0);
    fillNode->flags = UiFlagIgnores | (fillW < 1.0 ? UiFlagHidden : hidden);
    at<UiFill>(ide_panel_build.ids[IdeTrackFill])->colour = uiColour(UiThemeLit);
    UiNode* head = at<UiNode>(ide_panel_build.ids[IdeHead]);
    float hx = clamp((along - 0.5) * trackWidth, -trackWidth * 0.5 + 3.0, trackWidth * 0.5 - 3.0);
    head->position = float2(hx, 0.0);
    head->flags = UiFlagIgnores | hidden;
    UiFill* hf = at<UiFill>(ide_panel_build.ids[IdeHead]);
    hf->colour = uiColour(UiThemeTextBright);
    hf->border = uiColour(UiThemeBackdrop);
    hf->borderWidth = 1.0;
}

system ide_panel_dividers
    after ide_panel_show
    each entity e (in IdeDivider d, inout UiFill f)
{
    IdeGameState s = ideState(ideGame[0], ideGame.count);
    bool hide = d.tail != 0u && (s.flags & (IdeGameCut | IdeGameFixtures | IdeGameWaiting)) == 0u;
    uint flag = hide ? UiFlagHidden : 0u;
    at<UiNode>(e)->flags = flag;
    at<UiNode>(parentOf(e))->flags = flag;
    f.colour = uiColour(UiThemeEdgeSubtle);
}

// Each button: quiet at rest so toolbars read cleanly without heavy bricks; Pause/Play gets a subtle button frame;
// lit when toggled on. The track is a bordered recessed well.
system ide_panel_buttons
    after ide_panel_show
    each entity e (in Requests a, inout UiFill f)
{
    IdeGameState s = ideState(ideGame[0], ideGame.count);
    bool can = ideCan(a.verb, s);
    bool lit = ideLit(a.verb, s);
    bool hov = has<UiHovered>(e);
    bool prs = has<UiPressed>(e);
    if (a.verb == IdeRequestSeek) {
        f.colour = uiColour(hov || prs ? UiThemeHover : UiThemeInset);
        f.border = uiColour(hov || prs ? UiThemeEdge : UiThemeEdgeSubtle);
        f.borderWidth = 1.0;
        return;
    }
    if (a.verb == IdeRequestToggle) {
        f.colour = uiControlColour(prs, hov, lit, can);
        f.border = lit ? float4(0.0, 0.0, 0.0, 0.0) : uiColour(UiThemeEdgeSubtle);
        f.borderWidth = can && !lit ? 1.0 : 0.0;
    } else {
        f.colour = uiQuietColour(prs, hov, lit, can);
        f.borderWidth = 0.0;
    }
    at<UiNode>(e)->flags = ideHides(a.verb, s) ? (UiFlagTakesInput | UiFlagHidden) : UiFlagTakesInput;
}

// Each label: its words, colour and box, and its control's box; a button's goes with it out of the row. A menu's labels are shown and hidden
// by the menu.
system ide_panel_labels
    after ide_panel_buttons
    each entity e (inout TextLine t, in IdeLabel l)
{
    IdeGameState s = ideState(ideGame[0], ideGame.count);
    bool world = (s.flags & IdeGameWorld) != 0u;
    textClear(t);
    t.colour = uiControlTextColour(false, ideCan(l.verb, s));
    if (l.verb == IdeTextReadout) {
        t.colour = uiColour(UiThemeTextDim);
        if ((s.flags & IdeGameRuns) == 0u) {
            ideSetText(t, IdeTextNoGame);
        } else {
            if (world) {
                ideSetText(t, IdeTextGame);
                ideSetText(t, s.game0);
                ideSetText(t, s.game1);
                t.colour = uiColour(UiThemeText);
            } else {
                ideSetText(t, IdeTextPreview);
            }
            ideSetText(t, IdeTextFrame);
            textUint(t, s.frame);
            ideSetText(t, IdeTextSep);
            textFixed(t, s.time, 2u);
            ideSetText(t, IdeTextSeconds);
            if (world) {
                ideSetText(t, IdeTextTapeAt);
                textUint(t, s.tapeAt);
                ideSetText(t, IdeTextOf);
                textUint(t, s.tapeCount);
                ideSetText(t, IdeTextBackTo);
                textFixed(t, ideReach(s), 2u);
                ideSetText(t, IdeTextSeconds);
            }
            if ((s.flags & IdeGameStopped) != 0u) { ideSetText(t, IdeTextStopped); t.colour = uiColour(UiThemeWarn); }
            else if ((s.flags & IdeGameReplaying) != 0u) ideSetText(t, IdeTextReplaying);
            else if ((s.flags & IdeGamePaused) != 0u) ideSetText(t, IdeTextHeld);
        }
    } else if (l.verb == IdeTextCut) {
        t.colour = uiColour(UiThemeAccent);
        if ((s.flags & IdeGameCut) != 0u) {
            ideSetText(t, s.cut0);
            ideSetText(t, s.cut1);
        }
    } else if (l.verb == IdeTextMenuScene) {
        bool editing = (s.flags & IdeGameEditing) != 0u, plays = (s.flags & IdeGameScenePlays) != 0u;
        ideSetText(t, editing ? IdeTextSceneEdit : plays ? IdeTextScenePlay : IdeTextScene);
        t.colour = uiColour(!world ? UiThemeTextDim : editing || plays ? UiThemeAccent : UiThemeText);
    } else if (l.verb == IdeTextMenuWorld) {
        ideSetText(t, IdeTextWorld);
        t.colour = uiColour(world ? UiThemeText : UiThemeTextDim);
    } else if (l.verb == IdeRequestPlayWaiting) {
        ideSetText(t, IdeTextPlayIt);
        ideSetText(t, s.waiting0);
        ideSetText(t, s.waiting1);
    } else if (l.verb == IdeRequestFixture) {
        bool runs = (s.flags & IdeGameFixtureRuns) != 0u;
        ideSetText(t, runs ? IdeTextFixture : IdeTextNoFixture);
        if (runs) {
            ideSetText(t, s.fixture0);
            ideSetText(t, s.fixture1);
        }
    } else {
        ideSetText(t, ideWordsOf(l.verb, (s.flags & IdeGamePaused) != 0u));
    }
    if (ideLit(l.verb, s) && ideCan(l.verb, s)) t.colour = uiControlTextColour(true, true);
    UiNode* node = at<UiNode>(e);
    node->box = uiTextBox(t);
    // A control's words size it (the theme's control box), so every button and menu item stands the same height.
    Entity control = parentOf(e);
    if (has<UiMenuButton>(control)) {
        float2 half = float2(textLineWidth(t) + 13.0 + 2.0 * UiControlPad, max(UiControlHeight, textHeight(t.size))) * 0.5;
        at<UiNode>(control)->box = float4(-half, half);
    } else if (has<Requests>(control) || has<UiMenuItem>(control))
        at<UiNode>(control)->box = uiControlBox(t);
    if (!has<UiMenuOwner>(e))
        node->flags = ideHides(l.verb, s) ? UiFlagHidden : 0u;
}

system ide_panel_chevrons
    after ide_panel_labels
    each entity e (inout UiGlyph g) with IdeMenuChevron
{
    bool world = (ideState(ideGame[0], ideGame.count).flags & IdeGameWorld) != 0u;
    g.colour = uiColour(world ? UiThemeTextDim : UiThemeTextMuted);
}

// A menu's button (SCENE, WORLD): the library's skin, flat like any button that can't act while there's no world.
system ide_panel_menu_heads
    after ui2d_menu_button_skin, ide_panel_show
    each entity e (inout UiFill f) with UiMenuButton
{
    if (childCount(e) == 0u || !has<IdeLabel>(childAt(e, 0u))) return;
    if ((ideState(ideGame[0], ideGame.count).flags & IdeGameWorld) == 0u) f.colour = float4(0.0, 0.0, 0.0, 0.0);
}
