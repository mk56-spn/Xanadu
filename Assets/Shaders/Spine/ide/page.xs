module ide.page;
using engine.text as text;
using ui.ui2d as ui;
using ui.menu as menu;
using ui.theme;
using ide.code_singletons;
using ide.code_text;
using ide.singletons;
using ide.components;
using ide.events;
using ide.game_panel;
using ide.design as design;
using ide.properties as properties;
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
using ide.manual as manual;

// The IDE's page (Docs/engine.md §1.4): a masthead with the project's name and the sections, three columns under it, and the
// game's transport and timeline along the bottom. A section is a choice of panels and widths (`placeOf`, `UpdateColumns`):
// changing it moves the panels, which keep their state. The game can be small beside the code, or large (PageState.wide).
//
// The host draws some panels itself (the game, the code's text input, INSPECT's values, DATA's image): idePlaces says where a
// widget with HostPlace was laid out. The world is drawn over them, so nothing here has a background where they are.

/// The panels, numbered as the host's IdeSlot….
public const uint GamePanel = 0, ExplorerPanel = 1, ResourcesPanel = 2, CodePanelPlace = 3, InspectPanel = 4, DataPanel = 5,
    PerfPanel = 6, OutputPanel = 7, WorldPanel = 8, TimelinePanel = 9, DesignPanel = 10, PropertiesPanel = 11, Panels = 12;
/// The sections, in the masthead's order.
public const uint Source = 0, Ui = 1, WorldSection = 2, Assets = 3, Graph = 4, Performance = 5, Manual = 6, Sections = 7;
/// Where a panel is in a section.
const uint Nowhere = 0, Left = 1, Centre = 2, Right = 3, Bottom = 4;

const float Margin = 64, Gutter = 32, Narrow = 272, Middling = 400, Small = 576, Large = 1032;
const float TimelineHeight = 120, TallTimeline = 190;

/// What the host says for the masthead and the title: the project, the stack, what the disk refused; a frame's time on the GPU
/// and what it may take; flags.
struct HeadRow {
    uint4 project0; uint4 project1; uint4 stack0; uint4 stack1; uint4 stack2; uint4 stack3;
    uint4 note0; uint4 note1; uint4 note2; uint4 note3; uint4 folder0; uint4 folder1;
    float frameMs; float budgetMs; uint flags; uint pad0;
};
const uint HeadUnsaved = 1, HeadGraph = 2, HeadSpirv = 4;
inbox HeadRow ideHead[1];

/// How the page was left: (1, rows following, 0, 0), then (PageRow, wide, 0, 0).
inbox uint4 idePageWas[9];
/// The same now: (rows following, 0, 0, 0), then the row.
outbox uint4 idePage[2];
const uint PageRow = 4;
/// Where each panel of the host's was laid out this frame, in the world's pixels: (left, top, width, height); all 0 while hidden.
/// The last is the Manual's example.
outbox float4 idePlaces[13];

public singleton PageState {
    uint section;
    uint wide;              // 1 while the game is large
    uint arranged;          // the section and width the panels are arranged for, + 1
    Entity panels[12];
}

component SectionLink { uint section; }

/// Fills the world. Without a Stack, so that the code views, the overlay and the tip are placed over the page.
public singleton Root : ui.Widget { ui.Grow(1); }
singleton Page : ui.Column { ui.Box(float2(0, 0), half2(Margin, 24)); ui.Stack(ui.Vertical, 0, ui.Stretch); }
singleton Masthead : ui.Row { ui.Box(float2(0, 56)); ui.Stack(ui.Horizontal, 8, 0.5); ui.Border(ThemeEdge, ui.Bottom); }
singleton ProjectName : ui.Button { Asks(Projects, 0); ui.ClipText; ui.Box(float2(284, 40), 0); ui.Style(ThemeNone, ThemeTextBright, 0); text.Text(size: 28, face: text.SansSemibold); }
singleton FrameTime : ui.Label { ui.Style(ThemeNone, ThemeTextMuted, 0); text.Text(size: 13); }
singleton SaveButton : ui.Button { Asks(SaveCode, 0); ui.Box(float2(88, 36), 0); ui.Style(ThemeButton, ThemeTextMuted, 0); text.makeText("Save", 15, text.TextCentre, text.SansSemibold); }
prefab SectionButton : ui.Button { SectionLink; ui.Box(float2(0, 56), 12); ui.Style(ThemeNone, ThemeTextDim, 0); ui.Border(ThemeAccent, ui.Bottom, 0); }
prefab MastButton : ui.Button { ui.Box(float2(0, 36), 12); ui.Style(ThemeNone, ThemeTextDim, 0); }

singleton Main : ui.Row { ui.Grow(1); ui.Box(float2(0, 0), half2(0, 24)); ui.Stack(ui.Horizontal, Gutter, ui.Stretch); }
singleton LeftColumn : ui.Column { ui.Stack(ui.Vertical, 24, ui.Stretch); }
singleton CentreColumn : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 24, ui.Stretch); }
singleton RightColumn : ui.Column { ui.Stack(ui.Vertical, 24, ui.Stretch); }
singleton BottomRows : ui.Column { ui.Stack(ui.Vertical, 4, ui.Stretch); }
/// Holds a panel. Without a Stack, so that the panel fills it.
prefab PanelFrame : ui.Widget { }

/// The open stack's name, how it stands, and the ways of reading it.
singleton Title : ui.Row { ui.Box(float2(0, 84)); ui.Stack(ui.Horizontal, 4, 1); }
singleton TitleWords : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 0, ui.Stretch); }
singleton StackName : ui.Label { ui.ClipText; ui.Box(float2(0, 56)); ui.Style(ThemeNone, ThemeTextBright, 0); text.Text(size: 44, face: text.SansLight); }
singleton StackState : ui.Label { ui.ClipText; ui.Box(float2(0, 24)); ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 15); }
prefab ViewButton : ui.Button { ui.Box(float2(0, 28), 8); ui.Style(ThemeNone, ThemeTextDim, 0); }

void Start() { BuildPage(); BuildTitle(); BuildPanels(); TakeKept(); }

/// MORE's menu, the masthead's other buttons, and the two views of the code.
static const ui.Named Choices[4] = {
    { Browse, "Browse every stack" }, { SavePicture, "Save a picture of the game" }, { SaveData, "Save the data files" }, { OpenLook, "Colours…" }
};
static const ui.Named MastButtons[2] = { { SearchAll, "Search" }, { RevertCode, "Revert" } };
static const ui.Named Views[2] = { { ShowCode, "Code" }, { ShowSpirv, "SPIR-V" } };

void BuildPage()
{
    cmd.AddChild(Root, Page);
    cmd.AddChild(Page, Masthead);
    cmd.AddChild(Page, Main);
    cmd.AddChild(Page, manual.Manual);
    cmd.AddChild(Page, BottomRows);
    cmd.AddChild(Main, LeftColumn);
    cmd.AddChild(Main, CentreColumn);
    cmd.AddChild(Main, RightColumn);
    cmd.AddChild(Masthead, ProjectName);
    for (uint i = 0; i < Sections; i++) cmd.SpawnChild(Masthead, SectionButton, SectionLink(i), text.makeText(sectionName(i), 16));
    cmd.SpawnChild(Masthead, ui.Widget, ui.Grow(1));
    cmd.AddChild(Masthead, FrameTime);
    Entity more = cmd.SpawnChild(Masthead, MastButton, text.makeText("More", 16));
    Entity choices = menu.addMenu(more);
    for (uint c = 0; c < 4; c++) menu.addItem(choices, Choices[c].verb, Choices[c].words);
    for (uint b = 0; b < 2; b++) cmd.SpawnChild(Masthead, MastButton, Asks(MastButtons[b].verb, 0), text.makeText(MastButtons[b].words, 16));
    cmd.AddChild(Masthead, SaveButton);
    cmd.AddChild(Root, code.CodeView0);
    cmd.AddChild(Root, code.CodeView1);
    cmd.AddChild(Root, projects.ProjectOverlay);
    cmd.AddChild(Root, timeline.TimelineTip);
}

Characters sectionName(uint section)
{
    if (section == Source) return "Source";
    if (section == Ui) return "UI";
    if (section == WorldSection) return "World";
    if (section == Assets) return "Assets";
    if (section == Graph) return "Graph";
    if (section == Performance) return "Performance";
    return "Manual";
}

void BuildTitle()
{
    cmd.AddChild(Title, TitleWords);
    cmd.AddChild(TitleWords, StackName);
    cmd.AddChild(TitleWords, StackState);
    for (uint v = 0; v < 2; v++) cmd.SpawnChild(Title, ViewButton, Asks(Views[v].verb, 0), text.makeText(Views[v].words, 15));
    cmd.AddChild(CentreColumn, Title);
}

void BuildPanels()
{
    for (uint panel = 0; panel < Panels; panel++) {
        Entity frame = cmd.SpawnChild(CentreColumn, PanelFrame, ui.Hidden);
        PageState.panels[panel] = frame;
        Entity shown = timeline.TimelinePanel;
        if (panel == CodePanelPlace) shown = CodePanel;
        else if (panel == GamePanel) shown = GameArea;
        else if (panel == ExplorerPanel) shown = Explorer;
        else if (panel == WorldPanel) shown = World;
        else if (panel == ResourcesPanel) shown = resources.ResourcesPanel;
        else if (panel == InspectPanel) shown = inspect.InspectPanel;
        else if (panel == OutputPanel) shown = output.OutputPanel;
        else if (panel == DataPanel) shown = data.DataPanel;
        else if (panel == PerfPanel) shown = perf.PerfPanel;
        else if (panel == DesignPanel) shown = design.DesignPanel;
        else if (panel == PropertiesPanel) shown = properties.PropertiesPanel;
        cmd.AddChild(frame, shown);
    }
    cmd.Add(CodePanel, HostPlace(CodePanelPlace));
    cmd.AddChild(BottomRows, Transport);
}

void TakeKept() { if (idePageWas.count > 1 && idePageWas[1].x == PageRow) PageState.wide = idePageWas[1].y != 0 ? 1 : 0; }

/// Where a panel is in a section, or Nowhere. Panel number Panels is the Manual itself.
uint placeOf(uint panel, uint section)
{
    if (section == Manual || panel == Panels) return section == Manual && panel == Panels ? Centre : Nowhere;
    if (panel == TimelinePanel) return section == Source || section == Performance ? Bottom : Nowhere;
    if (section == Ui) return panel == DesignPanel ? Left : panel == GamePanel ? Centre : panel == PropertiesPanel ? Right : Nowhere;
    if (panel == GamePanel) return section == Graph || section == Performance ? Nowhere : Right;
    if (section == Source) return panel == ExplorerPanel ? Left : panel == CodePanelPlace ? Centre : panel == InspectPanel ? Right : Nowhere;
    if (section == WorldSection) return panel == WorldPanel ? Left : panel == InspectPanel ? Centre : Nowhere;
    if (section == Assets) return panel == ResourcesPanel ? Left : panel == DataPanel ? Centre : Nowhere;
    if (section == Graph) return panel == CodePanelPlace ? Centre : Nowhere;
    return panel == PerfPanel ? Centre : panel == OutputPanel ? Right : Nowhere;
}

uint sectionOf(uint panel)
{
    if (panel == Panels) return Manual;
    if (panel == ResourcesPanel || panel == DataPanel) return Assets;
    if (panel == PerfPanel || panel == OutputPanel) return Performance;
    if (panel == DesignPanel || panel == PropertiesPanel) return Ui;
    return panel == WorldPanel ? WorldSection : Source;
}

/// Goes to a clicked section. Call it before ide.requests' Send.
public void HandleInput() { PickSection(); PickWide(); ShowAskedPanel(); FollowSection(); }

/// Makes the game large, or small again.
void PickWide(WideButton, ui.Clicked[] clicks) { if ((clicks[0].buttons & 1) != 0) PageState.wide ^= 1; }

void PickSection(in SectionLink link, ui.Clicked[] clicks) { if ((clicks[0].buttons & 1) != 0) PageState.section = link.section; }

/// The panel the host asked to show, if any, is on the page.
void ShowAskedPanel()
{
    uint asked = RequestState.panelAsked;
    RequestState.panelAsked = 0;
    if (asked != 0 && asked <= Panels + 1 && placeOf(asked - 1, PageState.section) == Nowhere) PageState.section = sectionOf(asked - 1);
}

/// The Graph section shows the code's place as its graph, and Source puts the code back.
void FollowSection()
{
    if (ideHead.count == 0) return;
    bool graph = (ideHead[0].flags & HeadGraph) != 0, entered = PageState.arranged != 0 && (PageState.arranged - 1) / 2 != PageState.section;
    if (entered && PageState.section == Graph && !graph) cmd.Emit(Request(ShowGraph, 1, 0));
    else if (entered && PageState.section == Source && graph) cmd.Emit(Request(ShowCode, 1, 0));
    else if (!entered && graph && PageState.section == Source) PageState.section = Graph;
    else if (!entered && !graph && PageState.section == Graph) PageState.section = Source;
}

/// The panels, columns and words are the section's. Call it before ui.Layout.
public void Update() { Arrange(); UpdateSections(); UpdateMasthead(); UpdateViews(); }

/// Moves every panel to where the section has it.
void Arrange()
{
    uint section = PageState.section, wanted = section * 2 + PageState.wide + 1;
    if (PageState.arranged == wanted) return;
    PageState.arranged = wanted;
    bool wide = PageState.wide != 0;
    for (uint panel = 0; panel < Panels; panel++) {
        Entity frame = PageState.panels[panel];
        uint place = placeOf(panel, section);
        cmd.Set(frame, ui.Hidden, place == Nowhere);
        if (place == Nowhere) continue;
        cmd.AddChild(place == Left ? LeftColumn : place == Centre ? CentreColumn : place == Right ? RightColumn : BottomRows, frame);
        if (panel == TimelinePanel) at<ui.Box>(frame)->minSize.y = section == Performance ? TallTimeline : TimelineHeight;
        else if (panel != GamePanel || section == Ui) cmd.Add(frame, ui.Grow(1));
        else if (has<ui.Grow>(frame)) cmd.Remove(frame, ui.Grow);
    }
    bool code = placeOf(CodePanelPlace, section) != Nowhere, game = placeOf(GamePanel, section) != Nowhere;
    cmd.Set(Title, ui.Hidden, !code);
    cmd.Set(Main, ui.Hidden, section == Manual);
    cmd.Set(BottomRows, ui.Hidden, section == Manual);
    cmd.Set(manual.Manual, ui.Hidden, section != Manual);
    cmd.Set(LeftColumn, ui.Hidden, section == Graph || section == Performance || section == Source && wide);
    cmd.Set(RightColumn, ui.Hidden, section == Graph);
    design.show(section == Ui);
    cmd.Set(WideButton, ui.Hidden, section == Ui);
    LeftColumn.Box.minSize.x = section == Source || section == Ui ? Narrow : Middling;
    text.setText(WideButton, wide ? "Smaller" : "Larger");
    RightColumn.Box.minSize.x = section == Ui ? Middling : game && wide ? Large : Small;
}

void UpdateSections(in SectionLink link, ref ui.Style style, ref ui.Border border, ref text.Text t)
{
    bool here = link.section == PageState.section;
    style.textColour = here ? ThemeTextBright : ThemeTextDim;
    border.width = here ? 3 : 0;
    t.face = here ? text.SansSemibold : text.Sans;
}

void UpdateMasthead()
{
    if (ideHead.count == 0) return;
    HeadRow h = ideHead[0];
    bool unsaved = (h.flags & HeadUnsaved) != 0;
    text.textClear(ProjectName.Text);
    addPacked(ProjectName.Text, h.project0);
    addPacked(ProjectName.Text, h.project1);
    if (ProjectName.Text.count == 0) text.textAdd(ProjectName.Text, "Open a project");
    SaveButton.Style.background = unsaved ? ThemePrimary : ThemeButton;
    SaveButton.Style.textColour = unsaved ? ThemeSurface : ThemeTextMuted;

    text.textClear(FrameTime.Text);
    if (h.frameMs > 0) {
        text.textAddFixed(FrameTime.Text, h.frameMs, 2);
        text.textAdd(FrameTime.Text, " of ");
        text.textAddFixed(FrameTime.Text, h.budgetMs, 2);
        text.textAdd(FrameTime.Text, " ms");
    }
    FrameTime.Style.textColour = h.frameMs > h.budgetMs ? ThemeBad : ThemeTextMuted;

    text.textClear(StackName.Text);
    addPacked(StackName.Text, h.stack0);
    addPacked(StackName.Text, h.stack1);
    addPacked(StackName.Text, h.stack2);
    addPacked(StackName.Text, h.stack3);
    text.textClear(StackState.Text);
    addPacked(StackState.Text, h.note0);
    addPacked(StackState.Text, h.note1);
    addPacked(StackState.Text, h.note2);
    addPacked(StackState.Text, h.note3);
    bool refused = StackState.Text.count != 0;
    if (!refused && StackName.Text.count != 0) text.textAdd(StackState.Text, unsaved ? "Changed since you last saved, in " : "Saved in ");
    for (uint i = 0; !refused && StackName.Text.count != 0 && i < 2; i++) addPacked(StackState.Text, i == 0 ? h.folder0 : h.folder1);
    StackState.Style.textColour = refused ? ThemeBad : unsaved ? ThemeAccent : ThemeTextDim;
}

/// Appends up to 16 characters, four per uint, low byte first, to the first 0.
void addPacked(inout text.Text t, uint4 words)
{
    for (uint i = 0; i < 16; i++) {
        uint c = charAt(words, i);
        if (c == 0) return;
        text.textAddChar(t, c);
    }
}

void UpdateViews(in Asks a, ref ui.Style style, ref text.Text t, ViewButton)
{
    uint flags = ideHead.count != 0 ? ideHead[0].flags : 0;
    bool here = a.verb == ShowSpirv ? (flags & HeadSpirv) != 0 : (flags & (HeadSpirv | HeadGraph)) == 0;
    style.textColour = here ? ThemeTextBright : ThemeTextDim;
    t.face = here ? text.SansSemibold : text.Sans;
}

/// How the page is left, and where the host's panels are, are in idePage and idePlaces. Call it after ui.Layout.
public void Report() { ReportPage(); ReportPlaces(); }

void ReportPage()
{
    idePage[0] = uint4(1, 0, 0, 0);
    idePage[1] = uint4(PageRow, PageState.wide, 0, 0);
}

void ReportPlaces(in HostPlace p, in ui.Box b)
{
    if (p.panel <= Panels) idePlaces[p.panel] = b.order != 0 ? b.rect : float4(0, 0, 0, 0);
}
