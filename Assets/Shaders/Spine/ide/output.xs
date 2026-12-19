module ide.output;
use engine.text;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_theme;
use ui.ui2d_lines;
use ide.requests;
use ide.layout;

// The OUTPUT panel (Docs/engine.md §2): the last frame's failing GPU checks of the open stack, then its prints in the
// order the GPU made them, each with its file and line. The host reads them back and sends them as lines
// (`ideOutputLines`, numbered by `ideOutputAt`) under the words saying how many (`ideOutputText`). A line clicked asks
// for its place in the code (IdeRequestOutput, the line's key).

const uint IdeOutputRank = 3u;
const uint IdeOutputLinesList = 0u;

/// (the lines' number, how many, the words' characters, 0), (0, 0, 0, 0).
inbox uint4 ideOutputAt[2];
inbox uint4 ideOutputText[8];
inbox UiLine ideOutputLines[512];
/// (the lines' number taken + 1, 1 while the panel shows).
outbox uint4 ideOutputAck[1];

system ide_output_build
    after ide_layout_build
    once
{
    list Entity parts[4];    // the panel, its words, the rule, the lines
    list uint sent[1];
    list uint copy[1];
    list uint built[1];
    if (built[0] != 0u || ide_layout_build.built[0] == 0u) return;
    built[0] = 1u;
    Entity tab = ide_layout_build.tabs[IdeSlotOutput];
    let root = spawn;
    add child root to tab;
    add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeOutputRank, flags: 0u) to root;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to root;
    add UiFill(colour: uiColour(UiThemeSurface), radius: 0.0) to root;
    add DrawOrder(21u) to root;
    parts[0] = root;
    let bar = spawn;
    add child bar to root;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeOutputRank, flags: 0u) to bar;
    add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoHeight, main: UiAlignStart, cross: UiAlignCenter, columns: 0u,
        padding: UiPanelPad, spacing: UiControlGap, rowSpacing: 0.0, skew: 0.0) to bar;
    let label = spawn;
    add child label to bar;
    add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to label;
    add TextLine(count: 0u, size: UiEmCaption, colour: uiColour(UiThemeTextMuted)) to label;
    add DrawOrder(23u) to label;
    parts[1] = label;
    let rule = spawn;
    add child rule to root;
    add UiNode(box: uiCentred(float2(16.0, 1.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to rule;
    add UiFill(colour: uiColour(UiThemeEdgeSubtle), radius: 0.0) to rule;
    add DrawOrder(22u) to rule;
    parts[2] = rule;
    let lines = spawn;
    add child lines to root;
    add UiNode(box: uiCentred(float2(16.0, 16.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: IdeOutputRank, flags: UiFlagTakesInput | UiFlagClips) to lines;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 4.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to lines;
    add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to lines;
    add UiTakesInput to lines;
    add LinesRoot(which: IdeOutputLinesList, count: 0u, rowHeight: 22.0, em: UiEmCaption, headWidth: 150.0, order: 22u) to lines;
    parts[3] = lines;
}

system ide_output_take
    after ide_output_build
    once
{
    ide_output_build.copy[0] = 0u;
    if (ide_output_build.built[0] == 0u) return;
    if (ideOutputAt.count >= 2u && ideOutputAt[0].x + 1u != ide_output_build.sent[0] && ideOutputLines.count >= ideOutputAt[0].y) {
        ide_output_build.sent[0] = ideOutputAt[0].x + 1u;
        ide_output_build.copy[0] = 1u;
        at<LinesRoot>(ide_output_build.parts[3])->count = min(ideOutputAt[0].y, LinesMost);
    }
    bool shows = (get<UiNode>(ide_output_build.parts[0]).flags & UiFlagHidden) == 0u;
    ideOutputAck[0] = uint4(ide_output_build.sent[0], shows ? 1u : 0u, 0u, 0u);
}

system ide_output_copy
    after ide_output_take
    when ide_output_build.copy[0] != 0u
    each slot < 512
{
    if (slot < ideOutputLines.count) uiLines[ui2dLinesAt(IdeOutputLinesList, slot)] = ideOutputLines[slot];
}

system ide_output_chosen
    after ui2d_lines_click, ide_requests
    each event c of LineChosen
{
    if (c.lines.id != ide_output_build.parts[3].id || (c.buttons & 1u) == 0u) return;
    uint n;
    InterlockedAdd(ide_requests.count[0], 1u, n);
    ide_requests.requested[n % IdeMostRequests] = uint4(n + 1u, IdeRequestOutput, 1u, c.key);
}

system ide_output_paint
    after ui2d_theme_take, ide_output_take
    once
{
    if (ide_output_build.built[0] == 0u) return;
    at<UiFill>(ide_output_build.parts[0])->colour = uiColour(UiThemeSurface);
    at<UiFill>(ide_output_build.parts[2])->colour = uiColour(UiThemeEdgeSubtle);
    Entity label = ide_output_build.parts[1];
    TextLine t = get<TextLine>(label);
    textClear(t);
    for (uint k = 0u; k < 8u && k < ideOutputText.count; k++) t.chars[k] = ideOutputText[k];
    t.count = ideOutputAt.count > 0u ? min(ideOutputAt[0].z, TextMost) : 0u;
    t.colour = uiColour(UiThemeTextMuted);
    *at<TextLine>(label) = t;
    at<UiNode>(label)->box = uiTextBox(t);
}
