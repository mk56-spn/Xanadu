module ide.code;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_code;
use ide.layout;

// The code's views (Docs/engine.md §2): up to two side by side, each where the host's column leaves it room under its
// tabs. The text, its colours and its edits are the host's (the compiler's and Slang's are there): it sends each view's
// window of rows (`ideCodeRows`, `ideCodeCells`, one view's a frame, named by `ideCodeAt`, each frame until
// `ideCodeState` acknowledges its number) and its head each frame. Pointer events go back in `ideCodeEvents`.

/// (the view the window is of, how many rows, how many cells, 1 while a window is sent).
inbox uint4 ideCodeAt[1];
inbox CodeHead ideCodeHeads[2];
inbox CodeRow ideCodeRows[272];
inbox CodeCell ideCodeCells[24576];
inbox CodeBand ideCodeBands[64];
inbox uint2 ideCodeCarets[64];
inbox uint4 ideCodeMarks[512];
inbox float4 ideCodeColours[13];
/// A view's: (the window's number taken + 1, the scroll request applied, the top row, the left column as floats), then (the line under
/// the pointer + 1, its column, how far down the view its row is as a float, 1 while a drag holds it).
outbox uint4 ideCodeState[4];
outbox uint4 ideCodeEvents[32];

system ide_code_build
    after ide_layout_build
    once
{
    list Entity views[2];
    list uint built[1];
    if (built[0] != 0u || ide_layout_build.built[0] == 0u) return;
    built[0] = 1u;
    for (uint v = 0u; v < CodeViews; v++) {
        let view = spawn;
        add UiNode(box: uiCentred(float2(64.0, 64.0)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 2u, flags: UiFlagTakesInput | UiFlagHidden) to view;
        add UiTakesInput to view;
        add CodeView(which: v) to view;
        add UiFill(colour: float4(0.0, 0.0, 0.0, 0.0), radius: 0.0) to view;
        add DrawOrder(21u) to view;
        views[v] = view;
    }
}

system ide_code_take
    after ide_code_build
    once
{
    list uint take[1];
    take[0] = 0u;
    if (ide_code_build.built[0] == 0u || ideCodeHeads.count < CodeViews) return;
    if (ideCodeAt.count > 0u && ideCodeAt[0].w != 0u && ideCodeRows.count >= ideCodeAt[0].y && ideCodeCells.count >= ideCodeAt[0].z) take[0] = ideCodeAt[0].x + 1u;
    for (uint v = 0u; v < CodeViews; v++) {
        CodeHead h = ideCodeHeads[v];
        // A head whose window hasn't come keeps the window drawn, and only its place is updated.
        if (h.number + 1u != codeStates[v].number && take[0] != v + 1u) {
            codeHeads[v].rect = h.rect;
            codeHeads[v].flags = h.flags;
        } else codeHeads[v] = h;
        bool shows = (h.flags & CodeHeadShows) != 0u;
        UiNode* n = at<UiNode>(ide_code_build.views[v]);
        n->flags = UiFlagTakesInput | (shows ? 0u : UiFlagHidden);
        n->box = uiCentred(max(h.rect.zw, float2(1.0, 1.0)));
        n->position = h.rect.xy + h.rect.zw * 0.5;
    }
}

system ide_code_rows
    after ide_code_take
    when ide_code_take.take[0] != 0u
    each i < 272
{
    if (i < ideCodeAt[0].y) codeRows[(ide_code_take.take[0] - 1u) * CodeMostRows + i] = ideCodeRows[i];
}

system ide_code_cells
    after ide_code_take
    when ide_code_take.take[0] != 0u
    each i < 24576
{
    if (i < ideCodeAt[0].z) codeCells[(ide_code_take.take[0] - 1u) * CodeMostCells + i] = ideCodeCells[i];
}

system ide_code_parts
    after ide_code_take
    each i < 512
{
    if (i < ideCodeMarks.count) codeMarks[i] = ideCodeMarks[i];
    if (i < ideCodeBands.count) codeBands[i] = ideCodeBands[i];
    if (i < ideCodeCarets.count) codeCarets[i] = ideCodeCarets[i];
    if (i < ideCodeColours.count) codeColours[i] = ideCodeColours[i];
}

// Where the views stood when last scrolled, and the pointer events.
system ide_code_report
    each i < 32
{
    ideCodeEvents[i] = codeEvents[i];
    if (i >= CodeViews) return;
    CodeState st = codeStates[i];
    ideCodeState[i * 2u] = uint4(st.number, st.scrollAck, asuint(st.top), asuint(st.left));
    ideCodeState[i * 2u + 1u] = uint4(st.hoverLine, st.hoverColumn, asuint(st.hoverTop), st.held);
}
