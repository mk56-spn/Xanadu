module ide.game_panel;
use engine.text;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_press;
use ui.ui2d_menu;
use ui.ui2d_theme;
use ide.asks;
use ide.words;
use ide.layout;

// The game's panel: the first panel of the shader IDE's own Spine world (Docs/engine.md §1.4, step 3), the content of
// the dock's GAME tab (ide.layout), which sizes it. A column: the look bar (TRIANGLES … COMPARE, FIT … 270), the game's
// viewport (16:9, as big as the tab allows), and the transport (the game's bar of buttons, a track of the ring's reach
// that a press or a drag seeks on, and the readout). The viewport is a slot (IdeSlot): the world lays it out and the
// host puts the game's picture there. The transport keeps its core in view
// (pause and play, STEP, -1 f, -1 s, RUN 10s, REPLAY, RESET, SNAP, BACK) and folds the scene's (EDIT, PLAY, STOP,
// SAVE SCENE) and the world's (SAVE/LOAD WORLD, SAVE TAPE) into ui2d menus; NODE < > show while a paused frame is cut,
// FIXTURE while the stack has fixtures, PLAY <stack> while one waits. A press asks (ide.asks); it never does. The colours
// are the IDE theme's (ui.ui2d_theme), the words ide.words'. A tree spawned once, laid out by ui2d and drawn by
// ui2d_draw.

const float IdePad = UiPanelPad;
const float IdeGap = UiPanelPad;

/// A line of text saying its verb's words (ideWordsOf), or one of IdeSay*.
public component IdeLabel {
    uint verb;
}

/// The panel's nodes, by role (ide_panel_build.ids).
const uint IdeRoot = 0u, IdeLookRow = 1u, IdeViewport = 2u, IdeTransport = 3u, IdeBarRow = 4u, IdeTrack = 5u,
    IdeHead = 6u, IdeReadoutRow = 7u, IdeIds = 8u;

/// The look bar and the transport's buttons in the order they stand: (verb, row: 1 the look bar, 4 the transport's);
/// a verb 0 is a gap between groups, IdeSayMenuScene and IdeSayMenuWorld a menu.
const uint IdeButtonSlots = 30u;
uint2 ideButtonAt(uint i)
{
    uint2 rows[30] = {
        uint2(IdeAskTriangles, 1u), uint2(IdeAskUv, 1u), uint2(IdeAskInspect, 1u), uint2(IdeAskUndefined, 1u),
        uint2(IdeAskValues, 1u), uint2(IdeAskCost, 1u), uint2(IdeAskCompare, 1u), uint2(0u, 1u),
        uint2(IdeAskSizeFit, 1u), uint2(IdeAskSizeFull, 1u), uint2(IdeAskSizeHalf, 1u), uint2(IdeAskSizeQuarter, 1u),
        uint2(IdeAskToggle, 4u), uint2(IdeAskStep, 4u), uint2(IdeAskBackFrame, 4u), uint2(IdeAskBackSecond, 4u),
        uint2(IdeAskFast, 4u), uint2(IdeAskReplay, 4u), uint2(IdeAskReset, 4u), uint2(0u, 4u),
        uint2(IdeAskSnap, 4u), uint2(IdeAskRestore, 4u), uint2(0u, 4u),
        uint2(IdeSayMenuScene, 4u), uint2(IdeSayMenuWorld, 4u), uint2(0u, 4u),
        uint2(IdeAskNodeBack, 4u), uint2(IdeAskNodeOn, 4u), uint2(IdeAskFixture, 4u), uint2(IdeAskPlayWaiting, 4u) };
    return rows[min(i, IdeButtonSlots - 1u)];
}

/// A menu's items: the scene's, then the world's; 0 past its end.
const uint IdeMenuMost = 4u;
uint ideMenuItem(uint menu, uint k)
{
    uint items[8] = { IdeAskEdit, IdeAskPlay, IdeAskStop, IdeAskSaveScene,
        IdeAskSaveWorld, IdeAskLoadWorld, IdeAskTape, 0u };
    return items[min((menu == IdeSayMenuScene ? 0u : 4u) + k, 7u)];
}

float2 ideSizeOf(float4 box) { return box.zw - box.xy; }

/// Whether a verb's button stands out of the row: it has nothing to ask as the game stands.
bool ideHides(uint verb, IdeGameState s)
{
    if (verb == IdeAskPlayWaiting) return (s.flags & IdeGameWaiting) == 0u;
    if (verb == IdeAskNodeBack || verb == IdeAskNodeOn) return (s.flags & IdeGameCut) == 0u;
    if (verb == IdeAskFixture) return (s.flags & IdeGameFixtures) == 0u;
    return false;
}

/// Whether a verb's button is lit: what it turns on is on, or it is the way on (PLAY while paused, PLAY <stack>).
bool ideLit(uint verb, IdeGameState s)
{
    uint looks = s.looks;
    uint sizes = IdeLookSizeFull | IdeLookSizeHalf | IdeLookSizeQuarter;
    if (verb == IdeAskToggle) return (s.flags & IdeGamePaused) != 0u && ideCan(verb, s);
    if (verb == IdeAskPlayWaiting) return true;
    if (verb == IdeAskFixture) return (s.flags & IdeGameFixtureRuns) != 0u;
    if (verb == IdeAskTriangles) return (looks & IdeLookTriangles) != 0u;
    if (verb == IdeAskUv) return (looks & IdeLookUv) != 0u;
    if (verb == IdeAskInspect) return (looks & IdeLookInspect) != 0u;
    if (verb == IdeAskUndefined) return (looks & IdeLookUndefined) != 0u;
    if (verb == IdeAskValues) return (looks & IdeLookValues) != 0u;
    if (verb == IdeAskCost) return (looks & IdeLookCost) != 0u;
    if (verb == IdeAskCompare) return (looks & IdeLookCompare) != 0u;
    if (verb == IdeAskSizeFit) return (looks & sizes) == 0u;
    if (verb == IdeAskSizeFull) return (looks & IdeLookSizeFull) != 0u;
    if (verb == IdeAskSizeHalf) return (looks & IdeLookSizeHalf) != 0u;
    if (verb == IdeAskSizeQuarter) return (looks & IdeLookSizeQuarter) != 0u;
    return false;
}

// The tree, once, in the GAME tab. ids: the nodes by role (IdeRoot …).
system ide_panel_build
    after ide_layout_build
    once
{
    list uint ids[8];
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
        cross: UiAlignCenter, columns: 0u, padding: UiControlGap, spacing: UiControlGap, rowSpacing: 0.0, skew: 0.0) to looks;
    add UiFill(colour: uiColour(UiThemeSurface), radius: 4.0) to looks;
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
        padding: UiControlGap, spacing: UiControlGap, rowSpacing: 0.0, skew: 0.0) to transport;
    add UiFill(colour: uiColour(UiThemeSurface), radius: 4.0) to transport;
    add DrawOrder(1u) to transport;
    ids[IdeTransport] = transport.id;

    let bar = spawn;
    add child bar to transport;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to bar;
    add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoHeight, main: UiAlignStart,
        cross: UiAlignCenter, columns: 0u, padding: 0.0, spacing: UiControlGap, rowSpacing: 0.0, skew: 0.0) to bar;
    ids[IdeBarRow] = bar.id;

    uint rank = 1u;
    for (uint i = 0u; i < IdeButtonSlots; i++) {
        uint2 at = ideButtonAt(i);
        Entity row = at.y == 1u ? looks : bar;
        if (at.x == 0u) {
            let gap = spawn;
            add child gap to row;
            add UiNode(box: uiCentred(float2(UiGroupGap - UiControlGap, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to gap;
            continue;
        }
        if (at.x == IdeSayMenuScene || at.x == IdeSayMenuWorld) {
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
                cross: UiAlignCenter, columns: 0u, padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to head;
            add UiFill(colour: uiColour(UiThemeButton), radius: UiControlRadius) to head;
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

            let list = spawn;
            add child list to menu;
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 100u, flags: UiFlagIgnores | UiFlagHidden) to list;
            add UiContainer(flags: UiIsContainer | UiAutoWidth | UiAutoHeight, main: UiAlignStart, cross: UiAlignStretch,
                columns: 0u, padding: UiControlGap, spacing: UiControlGap, rowSpacing: 0.0, skew: 0.0) to list;
            add UiAnchor(point: float2(0.0, 0.0), pivot: float2(0.0, 1.0), inset: float2(0.0, -UiControlGap), flags: 1u, pad: 0.0) to list;
            add UiFill(colour: uiColour(UiThemeSurface), radius: UiControlRadius) to list;
            add UiMenuList(level: 0u, shown: 0u) to list;
            add UiMenuOwner(target: menu) to list;
            add DrawOrder(5u) to list;
            for (uint k = 0u; k < IdeMenuMost; k++) {
                uint verb = ideMenuItem(at.x, k);
                if (verb == 0u) break;
                let item = spawn;
                add child item to list;
                add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 101u + k, flags: UiFlagTakesInput | UiFlagHidden) to item;
                add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignStart,
                    cross: UiAlignCenter, columns: 0u, padding: UiControlPad, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to item;
                add UiFill(colour: uiColour(UiThemeButton), radius: UiControlRadius) to item;
                add UiTakesInput to item;
                add UiMenuItem(value: verb, level: 0u) to item;
                add UiMenuOwner(target: menu) to item;
                add DrawOrder(6u) to item;
                let words = spawn;
                add child words to item;
                add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to words;
                add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeText)) to words;
                add IdeLabel(verb: verb) to words;
                add UiMenuOwner(target: menu) to words;
                add DrawOrder(7u) to words;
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
        add UiFill(colour: uiColour(UiThemeButton), radius: UiControlRadius) to button;
        add UiTakesInput to button;
        add Asks(verb: at.x) to button;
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
    add UiNode(box: uiCentred(float2(16.0, 8.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 60u, flags: UiFlagTakesInput) to track;
    add UiFill(colour: uiColour(UiThemeInset), radius: 2.0) to track;
    add UiTakesInput to track;
    add UiDrags to track;
    add Asks(verb: IdeAskSeek) to track;
    add DrawOrder(2u) to track;
    ids[IdeTrack] = track.id;

    let mark = spawn;
    add child mark to track;
    add UiNode(box: float4(-2.0, -7.0, 2.0, 7.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagIgnores) to mark;
    add UiFill(colour: uiColour(UiThemeText), radius: 1.0) to mark;
    add DrawOrder(3u) to mark;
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
        add IdeLabel(verb: r == 0u ? IdeSayReadout : IdeSayCut) to line;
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
    at<UiFill>(ide_panel_build.ids[IdeLookRow])->colour = uiColour(UiThemeSurface);
    at<UiFill>(ide_panel_build.ids[IdeTransport])->colour = uiColour(UiThemeSurface);

    uint track = ide_panel_build.ids[IdeTrack];
    uint hidden = (s.flags & IdeGameRuns) == 0u ? UiFlagHidden : 0u;
    at<UiNode>(track)->flags = UiFlagTakesInput | hidden;
    float along = 0.0;
    float from = ideReach(s);
    along = saturate((s.time - from) / max(ideSpan(s) - from, 1.0 / 240.0));
    float trackWidth = ideSizeOf(get<UiLaid>(track).box).x;
    UiNode* head = at<UiNode>(ide_panel_build.ids[IdeHead]);
    head->position = float2((along - 0.5) * trackWidth, 0.0);
    head->flags = UiFlagIgnores | hidden;
    at<UiFill>(ide_panel_build.ids[IdeHead])->colour = uiColour(UiThemeText);
}

// Each button: its fill by the theme's control states (flat while it can't ask); out of its row when it has nothing to
// ask. The track too, a well lit under the pointer.
system ide_panel_buttons
    after ide_panel_show
    each entity e (in Asks a, inout UiFill f)
{
    IdeGameState s = ideState(ideGame[0], ideGame.count);
    bool can = ideCan(a.verb, s);
    float4 colour = uiControlColour(has<UiPressed>(e), has<UiHovered>(e), ideLit(a.verb, s), can);
    if (a.verb == IdeAskSeek) colour = uiColour(has<UiHovered>(e) || has<UiPressed>(e) ? UiThemeHover : UiThemeInset);
    f.colour = colour;
    if (a.verb != IdeAskSeek)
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
    if (l.verb == IdeSayReadout) {
        t.colour = uiColour(UiThemeTextDim);
        if ((s.flags & IdeGameRuns) == 0u) {
            ideSay(t, IdeSayNoGame);
        } else {
            if (world) {
                ideSay(t, IdeSayGame);
                ideSay(t, s.game0);
                ideSay(t, s.game1);
                t.colour = uiColour(UiThemeText);
            } else {
                ideSay(t, IdeSayPreview);
            }
            ideSay(t, IdeSayFrame);
            textUint(t, s.frame);
            textPut(t, 32u);
            textFixed(t, s.time, 2u);
            ideSay(t, IdeSaySeconds);
            if (world) {
                ideSay(t, IdeSayTapeAt);
                textUint(t, s.tapeAt);
                ideSay(t, IdeSayOf);
                textUint(t, s.tapeCount);
            }
            if ((s.flags & IdeGameStopped) != 0u) { ideSay(t, IdeSayStopped); t.colour = uiColour(UiThemeWarn); }
            else if ((s.flags & IdeGameReplaying) != 0u) ideSay(t, IdeSayReplaying);
            else if ((s.flags & IdeGamePaused) != 0u) ideSay(t, IdeSayHeld);
        }
    } else if (l.verb == IdeSayCut) {
        t.colour = uiColour(UiThemeAccent);
        if ((s.flags & IdeGameCut) != 0u) {
            ideSay(t, s.cut0);
            ideSay(t, s.cut1);
        }
    } else if (l.verb == IdeSayMenuScene) {
        bool editing = (s.flags & IdeGameEditing) != 0u, plays = (s.flags & IdeGameScenePlays) != 0u;
        ideSay(t, editing ? IdeSaySceneEdit : plays ? IdeSayScenePlay : IdeSayScene);
        t.colour = uiColour(!world ? UiThemeTextDim : editing || plays ? UiThemeAccent : UiThemeText);
    } else if (l.verb == IdeSayMenuWorld) {
        ideSay(t, IdeSayWorld);
        t.colour = uiColour(world ? UiThemeText : UiThemeTextDim);
    } else if (l.verb == IdeAskPlayWaiting) {
        ideSay(t, IdeSayPlayIt);
        ideSay(t, s.waiting0);
        ideSay(t, s.waiting1);
    } else if (l.verb == IdeAskFixture) {
        bool runs = (s.flags & IdeGameFixtureRuns) != 0u;
        ideSay(t, runs ? IdeSayFixture : IdeSayNoFixture);
        if (runs) {
            ideSay(t, s.fixture0);
            ideSay(t, s.fixture1);
        }
    } else {
        ideSay(t, ideWordsOf(l.verb, (s.flags & IdeGamePaused) != 0u));
    }
    if (ideLit(l.verb, s) && ideCan(l.verb, s)) t.colour = uiControlTextColour(true, true);
    UiNode* node = at<UiNode>(e);
    node->box = uiTextBox(t);
    // A control's words size it (the theme's control box), so every button and menu item stands the same height.
    Entity control = parentOf(e);
    if (has<Asks>(control) || has<UiMenuButton>(control) || has<UiMenuItem>(control))
        at<UiNode>(control)->box = uiControlBox(t);
    if (!has<UiMenuOwner>(e))
        node->flags = ideHides(l.verb, s) ? UiFlagHidden : 0u;
}

// A menu's button (SCENE, WORLD): the library's skin, flat like any button that can't act while there's no world.
system ide_panel_menu_heads
    after ui2d_menu_button_skin, ide_panel_show
    each entity e (inout UiFill f) with UiMenuButton
{
    if (childCount(e) == 0u || !has<IdeLabel>(childAt(e, 0u))) return;
    if ((ideState(ideGame[0], ideGame.count).flags & IdeGameWorld) == 0u) f.colour = uiControlColour(false, false, false, false);
}
