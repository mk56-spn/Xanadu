module ide.output;
using engine.text as text;
using ui.ui2d as ui;
using ui.lines as lines;
using ui.theme;
using ide.events;

// The OUTPUT panel (Docs/engine.md §2): the last frame's failing GPU checks of the open stack, then its prints in order,
// each with its file and line. The host sends them as lines (`ideOutputLines`, numbered by `ideOutputAt`) under the summary
// words (`ideOutputText`). A clicked line asks for its place in the code (Output, with the line's key).

const uint OutputLinesList = 0;

/// (lines number, line count, summary character count, 0), (0, 0, 0, 0).
inbox uint4 ideOutputAt[2];
inbox uint4 ideOutputText[8];
inbox lines.Line ideOutputLines[512];
/// (lines number taken + 1, 1 while the panel shows, 0, 0).
outbox uint4 ideOutputAck[1];

public singleton OutputPanel : ui.Column { ui.Grow(1); ui.Stack(ui.Vertical, 0, ui.Stretch); ui.Style(ThemeSurface, ThemeText, 0); }
singleton Head : ui.Row { ui.Box(float2(0, 0), 6); ui.Stack(ui.Horizontal, 6, 0.5); }
singleton Summary : ui.Label { ui.Style(ThemeNone, ThemeTextMuted, 0); text.Text(size: 13); }
singleton Rule : ui.Widget { ui.Box(float2(0, 1)); ui.Style(ThemeHairline, ThemeText, 0); }

singleton OutputState { Entity list; uint sent; uint copy; }

void Start()
{
    cmd.AddChild(OutputPanel, Head);
    cmd.AddChild(OutputPanel, Rule);
    cmd.AddChild(Head, Summary);
    OutputState.list = lines.addLines(OutputPanel, OutputLinesList, 150, 22, 13);
}

/// Copies new output lines from the host. Call it before lines.Update.
public void TakeData()
{
    TakeHeader();
    if (OutputState.copy != 0) CopyLines();
}

/// Emits Output requests when a line is clicked. Call it after lines.HandleInput and before ide.requests' Send.
public void HandleInput() { HearChosen(); }

/// Updates the summary label and acknowledges the host. Call it before ui.Layout.
public void Update() { UpdateSummary(); Acknowledge(); }

void TakeHeader()
{
    OutputState.copy = 0;
    if (ideOutputAt.count < 2) return;
    uint4 head = ideOutputAt[0];
    if (head.x + 1 == OutputState.sent || ideOutputLines.count < head.y) return;
    OutputState.sent = head.x + 1;
    OutputState.copy = 1;
    lines.setCount(OutputState.list, head.y);
}

[Threads(512)]
void CopyLines(uint slot)
{
    if (slot < ideOutputLines.count) lines.setLine(OutputLinesList, slot, ideOutputLines[slot]);
}

void HearChosen(lines.LineChosen c)
{
    if (c.lines == OutputState.list && (c.buttons & 1) != 0) cmd.Emit(Request(Output, 1, c.key));
}

void UpdateSummary()
{
    text.Text* t = at<text.Text>(Summary);
    text.textClear(*t);
    uint len = ideOutputAt.count > 0 ? min(ideOutputAt[0].z, text.MaxTextChars) : 0;
    for (uint i = 0; i < len && (i >> 4) < ideOutputText.count; i++) {
        uint4 row = ideOutputText[i >> 4];
        text.textAddChar(*t, (row[(i >> 2) & 3] >> ((i & 3) * 8)) & 0xFF);
    }
}

void Acknowledge()
{
    bool shows = get<ui.Box>(OutputPanel).order != 0;
    ideOutputAck[0] = uint4(OutputState.sent, shows ? 1 : 0, 0, 0);
}
