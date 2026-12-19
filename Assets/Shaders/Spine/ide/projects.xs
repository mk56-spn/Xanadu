module ide.projects;
use engine.input;
use engine.text;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_press;
use ui.ui2d_theme;
use ide.requests;
use ide.words;

// Opening a project (Docs/engine.md step 7; a project is a top-level package with the packages under it and the ones
// it uses, as a C# solution is its projects and their references: Docs/xslang/spine.md §2.1). While the host says the
// IDE waits for one (IdeGamePicking), a card over the whole world (on its backing: the host hides its panels meanwhile) lists the projects the host sends in `ideProjects`:
// each a button saying its name and what it holds. A press asks IdeRequestProject with the row's place; Enter asks the one
// opened last. The world holds the pointer meanwhile, so nothing under the card takes it.

const uint IdeProjectMost = 16u;
const float IdeProjectWidth = 540.0;
const uint IdeProjectRank = 900u;

/// A project as the host sends it: its name and a line about it (four characters a uint, low byte first, to the first
/// 0 of each uint4), whether it was opened last (flags 1).
public struct IdeProjectRow {
    uint4 name0;
    uint4 name1;
    uint4 note0;
    uint4 note1;
    uint4 note2;
    uint4 note3;
    uint flags;
    uint pad0;
    uint pad1;
    uint pad2;
};

inbox IdeProjectRow ideProjects[16];

const uint4 IdeTextProjTitle = uint4(0x4E45504Fu, 0x50204120u, 0x454A4F52u, 0x00005443u);   // "OPEN A PROJECT"
const uint4 IdeTextProjHint = uint4(0x65746E45u, 0x6F203A72u, 0x206E6570u, 0x7473616Cu);    // "Enter: open last"

/// A divider rule inside the project picker card.
public tag IdeProjectRule;

/// A row's line: 0 its name, 1 its note; the title and the hint are IdeProjectTitle and IdeProjectHint.
public component IdeProjectLine {
    uint row;
    uint part;
}
const uint IdeProjectTitle = 100u, IdeProjectHint = 101u;

/// A project's button: its row.
public component IdeProjectButton {
    uint row;
}

bool ideProjectsShown(IdeGameState s)
{
    return (s.flags & IdeGamePicking) != 0u;
}

// The card, once: a backdrop over the world that takes the pointer, the card, its title, a button per row, the hint.
system ide_projects_build
    once
{
    list Entity root[1];
    list Entity card[1];
    list uint built[1];
    if (built[0] != 0u) return;
    built[0] = 1u;

    float2 size = ideState(ideGame[0], ideGame.count).size;
    let back = spawn;
    add UiNode(box: uiCentred(size), position: size * 0.5, turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeProjectRank, flags: UiFlagTakesInput | UiFlagHidden) to back;
    add UiFill(colour: uiColour(UiThemeBacking), radius: 0.0) to back;
    add UiTakesInput to back;
    add DrawOrder(80u) to back;
    root[0] = back;

    let panel = spawn;
    add child panel to back;
    add UiNode(box: uiCentred(float2(IdeProjectWidth, 0.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeProjectRank + 1u, flags: UiFlagHidden) to panel;
    add UiContainer(flags: UiIsContainer | UiAutoHeight, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 18.0, spacing: 6.0, rowSpacing: 0.0, skew: 0.0) to panel;
    add UiFill(colour: uiColour(UiThemeSurface), radius: 10.0, border: uiColour(UiThemeEdge), borderWidth: 1.0) to panel;
    add DrawOrder(81u) to panel;
    card[0] = panel;

    let title = spawn;
    add child title to panel;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to title;
    add TextLine(count: 0u, size: UiEmTitle, colour: uiColour(UiThemeTextBright)) to title;
    add IdeProjectLine(row: IdeProjectTitle, part: 0u) to title;
    add DrawOrder(83u) to title;

    let topRule = spawn;
    add child topRule to panel;
    add UiNode(box: uiCentred(float2(16.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to topRule;
    add UiFill(colour: uiColour(UiThemeEdgeSubtle), radius: 0.0) to topRule;
    add IdeProjectRule to topRule;
    add DrawOrder(82u) to topRule;

    for (uint i = 0u; i < IdeProjectMost; i++) {
        let button = spawn;
        add child button to panel;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeProjectRank + 2u + i, flags: UiFlagTakesInput | UiFlagHidden) to button;
        add UiContainer(flags: UiIsContainer | UiAutoHeight, main: UiAlignStart, cross: UiAlignStart, columns: 0u,
            padding: 10.0, spacing: 3.0, rowSpacing: 0.0, skew: 0.0) to button;
        add UiFill(colour: uiColour(UiThemeRaised), radius: 6.0, border: uiColour(UiThemeEdgeSubtle), borderWidth: 1.0) to button;
        add UiTakesInput to button;
        add Requests(verb: IdeRequestProject) to button;
        add RequestsWith(value: float(i)) to button;
        add IdeProjectButton(row: i) to button;
        add DrawOrder(82u) to button;
        for (uint part = 0u; part < 2u; part++) {
            let words = spawn;
            add child words to button;
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to words;
            add TextLine(count: 0u, size: part == 0u ? UiEmTitle : UiEmCaption, colour: uiColour(UiThemeText)) to words;
            add IdeProjectLine(row: i, part: part) to words;
            add DrawOrder(83u) to words;
        }
    }

    let botRule = spawn;
    add child botRule to panel;
    add UiNode(box: uiCentred(float2(16.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to botRule;
    add UiFill(colour: uiColour(UiThemeEdgeSubtle), radius: 0.0) to botRule;
    add IdeProjectRule to botRule;
    add DrawOrder(82u) to botRule;

    let hint = spawn;
    add child hint to panel;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: UiFlagHidden) to hint;
    add TextLine(count: 0u, size: UiEmCaption, colour: uiColour(UiThemeTextDim)) to hint;
    add IdeProjectLine(row: IdeProjectHint, part: 0u) to hint;
    add DrawOrder(83u) to hint;
}

// Every frame: the backdrop over the world and shown while the host waits for a project; the card in its middle.
system ide_projects_show
    after ide_projects_build, ui2d_theme_take
    once
{
    if (ide_projects_build.built[0] == 0u) return;
    IdeGameState s = ideState(ideGame[0], ideGame.count);
    bool shown = ideProjectsShown(s);
    UiNode* back = at<UiNode>(ide_projects_build.root[0]);
    back->box = uiCentred(s.size);
    back->position = s.size * 0.5;
    back->flags = shown ? UiFlagTakesInput : (UiFlagTakesInput | UiFlagHidden);
    at<UiFill>(ide_projects_build.root[0])->colour = float4(uiColour(UiThemeBackdrop).rgb, 1.0);
    UiNode* card = at<UiNode>(ide_projects_build.card[0]);
    card->flags = shown ? 0u : UiFlagHidden;
    UiFill* cf = at<UiFill>(ide_projects_build.card[0]);
    cf->colour = uiColour(UiThemeSurface);
    cf->border = uiColour(UiThemeEdge);
    cf->borderWidth = 1.0;
}

system ide_projects_rules
    after ide_projects_show
    each entity e (inout UiNode n, inout UiFill f) with IdeProjectRule
{
    bool shown = ideProjectsShown(ideState(ideGame[0], ideGame.count));
    n.flags = shown ? 0u : UiFlagHidden;
    f.colour = uiColour(UiThemeEdgeSubtle);
}

// Each button: shown for a row the host sent, accented for the one opened last, lifted on hover and press.
system ide_projects_buttons
    after ide_projects_show
    each entity e (in IdeProjectButton b, inout UiFill f)
{
    bool shown = ideProjectsShown(ideState(ideGame[0], ideGame.count)) && b.row < ideProjects.count;
    at<UiNode>(e)->flags = shown ? UiFlagTakesInput : (UiFlagTakesInput | UiFlagHidden);
    bool last = shown && (ideProjects[b.row].flags & 1u) != 0u;
    bool hov = has<UiHovered>(e), prs = has<UiPressed>(e);
    if (prs) {
        f.colour = uiColour(UiThemePressed);
        f.border = uiColour(UiThemeAccent);
    } else if (last) {
        f.colour = hov ? uiColour(UiThemeLit) : uiColour(UiThemeSelected);
        f.border = uiColour(UiThemeAccent);
    } else if (hov) {
        f.colour = uiColour(UiThemeHover);
        f.border = uiColour(UiThemeEdge);
    } else {
        f.colour = uiColour(UiThemeRaised);
        f.border = uiColour(UiThemeEdgeSubtle);
    }
    f.borderWidth = 1.0;
}

// Each line: its words, its colour, its box; hidden with its button or the card.
system ide_projects_lines
    after ide_projects_buttons
    each entity e (inout TextLine t, in IdeProjectLine l)
{
    bool shown = ideProjectsShown(ideState(ideGame[0], ideGame.count)) && (l.row >= IdeProjectTitle || l.row < ideProjects.count);
    textClear(t);
    if (shown) {
        if (l.row == IdeProjectTitle) {
            ideSetText(t, IdeTextProjTitle);
            t.colour = uiColour(UiThemeTextBright);
        } else if (l.row == IdeProjectHint) {
            ideSetText(t, IdeTextProjHint);
            t.colour = uiColour(UiThemeTextDim);
        } else {
            IdeProjectRow row = ideProjects[l.row];
            bool last = (row.flags & 1u) != 0u;
            if (l.part == 0u) {
                ideSetText(t, row.name0);
                ideSetText(t, row.name1);
                t.colour = uiColour(last ? UiThemeTextLit : UiThemeTextBright);
            } else {
                ideSetText(t, row.note0);
                ideSetText(t, row.note1);
                ideSetText(t, row.note2);
                ideSetText(t, row.note3);
                t.colour = last ? uiColour(UiThemeTextLit) * float4(1.0, 1.0, 1.0, 0.8) : uiColour(UiThemeTextDim);
            }
        }
    }
    UiNode* node = at<UiNode>(e);
    node->box = uiTextBox(t);
    node->flags = shown ? 0u : UiFlagHidden;
}

// Enter while the card shows: the project opened last.
system ide_projects_enter
    after ide_requests_commands, input_ingest
    once
{
    if (!ideProjectsShown(ideState(ideGame[0], ideGame.count))) return;
    uint input = input_ingest.state[0];
    if (input == 0u || !has<KeyBits>(input - 1u) || !keyPressed(get<KeyBits>(input - 1u), KeyReturn)) return;
    for (uint i = 0u; i < ideProjects.count && i < IdeProjectMost; i++) {
        if ((ideProjects[i].flags & 1u) == 0u) continue;
        uint n = ide_requests.count[0];
        ide_requests.count[0] = n + 1u;
        ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, IdeRequestProject, 1u, asuint(float(i)));
        return;
    }
}
