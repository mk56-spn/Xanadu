module ide.projects;
using engine.input;
using engine.text as text;
using ui.ui2d as ui;
using ui.theme;
using ide.events;
using ide.components;
using ide.game_state;

// Opening a project (Docs/engine.md §1.4): while GamePicking is set in ideGame, a full-world backdrop and centered card list
// the projects sent in `ideProjects`. Clicking a row asks Project with its index; Enter asks the row marked as opened last.

const uint MaxProjects = 16;
const float CardWidth = 540;

/// A project row: name (32 chars), note (64 chars), flags (1 = opened last).
public struct ProjectRow {
    uint4 name0; uint4 name1;
    uint4 note0; uint4 note1; uint4 note2; uint4 note3;
    uint flags; uint pad0; uint pad1; uint pad2;
};

inbox ProjectRow ideProjects[16];

component ProjectButton { uint row; }

public singleton ProjectOverlay : ui.Column {
    ui.Hidden; ui.Control; ui.Position(float2(0, 0)); ui.Stack(ui.Vertical, 0, 0.5, 0.5);
    ui.Style(ThemeBackdrop, ThemeText, 0);
}
singleton Card : ui.Column { ui.Box(float2(CardWidth, 0), 18); ui.Stack(ui.Vertical, 6, ui.Stretch); ui.Style(ThemeSurface, ThemeText, 10); }
singleton Title : ui.Label { ui.Style(ThemeNone, ThemeTextBright, 0); text.makeText("Open a project", 16); }
singleton TopRule : ui.Widget { ui.Box(float2(0, 1)); ui.Style(ThemeHairline, ThemeText, 0); }
singleton BottomRule : ui.Widget { ui.Box(float2(0, 1)); ui.Style(ThemeHairline, ThemeText, 0); }
singleton Hint : ui.Label { ui.Style(ThemeNone, ThemeTextDim, 0); text.makeText("Enter: open last", 12); }

prefab RowButton : ui.Column {
    ProjectButton; ui.Control; ui.Hidden; ui.Box(float2(0, 0), 10); ui.Stack(ui.Vertical, 3);
    ui.Style(ThemeRaised, ThemeText, 6);
}
prefab RowName : ui.Label { ui.ClipText; ui.Box(float2(0, 22)); ui.Style(ThemeNone, ThemeTextBright, 0); text.Text(size: 16); }
prefab RowNote : ui.Label { ui.ClipText; ui.Box(float2(0, 18)); ui.Style(ThemeNone, ThemeTextDim, 0); text.Text(size: 12); }

void Start()
{
    cmd.AddChild(ProjectOverlay, Card);
    cmd.AddChild(Card, Title);
    cmd.AddChild(Card, TopRule);
    for (uint i = 0; i < MaxProjects; i++) {
        Entity btn = cmd.SpawnChild(Card, RowButton, ProjectButton(i), Asks(Project, float(i)));
        cmd.SpawnChild(btn, RowName);
        cmd.SpawnChild(btn, RowNote);
    }
    cmd.AddChild(Card, BottomRule);
    cmd.AddChild(Card, Hint);
}

/// Handles Enter to open the last-opened project while the overlay shows. Call it before ide.requests' Send.
public void HandleInput() { HandleEnter(); }

/// Shows the overlay and binds project rows. Call it before ui.Layout.
public void Update() { UpdateOverlay(); UpdateRows(); }

void HandleEnter()
{
    if ((game().flags & GamePicking) == 0 || !keyPressed(KeyReturn)) return;
    for (uint i = 0; i < min(ideProjects.count, MaxProjects); i++) {
        if ((ideProjects[i].flags & 1) == 0) continue;
        cmd.Emit(Request(Project, 1, asuint(float(i))));
        return;
    }
}

void UpdateOverlay()
{
    GameState s = game();
    bool shown = (s.flags & GamePicking) != 0;
    cmd.Set(ProjectOverlay, ui.Hidden, !shown);
    at<ui.Box>(ProjectOverlay)->minSize = s.size;
}

void UpdateRows(Entity e, in ProjectButton b)
{
    bool shown = (game().flags & GamePicking) != 0 && b.row < ideProjects.count;
    cmd.Set(e, ui.Hidden, !shown);
    if (!shown) return;
    ProjectRow row = ideProjects[b.row];
    bool last = (row.flags & 1) != 0;
    cmd.Set(e, ui.Selected, last);
    at<ui.Style>(e)->background = last ? ThemeSelected : ThemeRaised;

    text.Text* name = at<text.Text>(childAt(e, 0));
    text.textClear(*name);
    addPacked(*name, row.name0);
    addPacked(*name, row.name1);
    name->colour = Theme.colours[last ? ThemeTextSelected : ThemeTextBright];

    text.Text* note = at<text.Text>(childAt(e, 1));
    text.textClear(*note);
    addPacked(*note, row.note0);
    addPacked(*note, row.note1);
    addPacked(*note, row.note2);
    addPacked(*note, row.note3);
    note->colour = last ? Theme.colours[ThemeTextSelected] * float4(1, 1, 1, 0.8) : Theme.colours[ThemeTextDim];
}

void addPacked(inout text.Text t, uint4 words)
{
    for (uint i = 0; i < 16; i++) {
        uint c = (words[i >> 2] >> ((i & 3) * 8)) & 0xFF;
        if (c == 0) return;
        text.textAddChar(t, c);
    }
}
