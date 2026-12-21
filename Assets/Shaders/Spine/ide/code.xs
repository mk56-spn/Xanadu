module ide.code;
using ui.code_view as codeView;

// The code panel's views (Docs/engine.md §1.4): up to two side by side, fed by the host (`ideCodeHeads`, `ideCodeRows`,
// `ideCodeCells`, `ideCodeBands`, `ideCodeCarets`, `ideCodeMarks`, `ideCodeColours`) and reporting scroll/hover state and
// pointer events back in `ideCodeState` and `ideCodeEvents`.

/// (view index, row count, cell count, 1 while a window is sent).
inbox uint4 ideCodeAt[1];
inbox codeView.CodeHead ideCodeHeads[2];
inbox codeView.CodeRow ideCodeRows[272];
inbox codeView.CodeCell ideCodeCells[24576];
inbox codeView.CodeBand ideCodeBands[64];
inbox uint2 ideCodeCarets[64];
inbox uint4 ideCodeMarks[512];
inbox float4 ideCodeColours[13];

/// Per view: (window number taken + 1, scroll ack, top row, left col), (hover line + 1, hover col, hover top, held).
outbox uint4 ideCodeState[4];
outbox uint4 ideCodeEvents[32];

public singleton CodeView0 : codeView.ViewWidget { codeView.CodeView(0); }
public singleton CodeView1 : codeView.ViewWidget { codeView.CodeView(1); }

singleton CodeTakeState { uint take; }

void Start()
{
    codeView.bindView(0, CodeView0);
    codeView.bindView(1, CodeView1);
}

/// Copies the latest code window and metadata from the host into ui.code_view. Call it before codeView.HandleInput.
public void TakeData()
{
    TakeHeads();
    if (CodeTakeState.take != 0) { CopyRows(); CopyCells(); }
    CopyParts();
}

/// Reports scroll/hover state and pointer events back to the host. Call it after codeView.HandleInput.
public void Report() { WriteReport(); }

void TakeHeads()
{
    CodeTakeState.take = 0;
    if (ideCodeHeads.count < codeView.Views) return;
    if (ideCodeAt.count > 0 && ideCodeAt[0].w != 0 && ideCodeRows.count >= ideCodeAt[0].y && ideCodeCells.count >= ideCodeAt[0].z)
        CodeTakeState.take = ideCodeAt[0].x + 1;
    for (uint v = 0; v < codeView.Views; v++) {
        codeView.CodeHead h = ideCodeHeads[v];
        if (h.number + 1 != codeView.states[v].number && CodeTakeState.take != v + 1) {
            codeView.heads[v].rect = h.rect;
            codeView.heads[v].flags = h.flags;
        } else codeView.heads[v] = h;
    }
}

[Threads(272)]
void CopyRows(uint i)
{
    if (ideCodeAt.count > 0 && i < ideCodeAt[0].y)
        codeView.rows[(CodeTakeState.take - 1) * codeView.MostRows + i] = ideCodeRows[i];
}

[Threads(24576)]
void CopyCells(uint i)
{
    if (ideCodeAt.count > 0 && i < ideCodeAt[0].z)
        codeView.cells[(CodeTakeState.take - 1) * codeView.MostCells + i] = ideCodeCells[i];
}

[Threads(512)]
void CopyParts(uint i)
{
    if (i < ideCodeMarks.count) codeView.marks[i] = ideCodeMarks[i];
    if (i < ideCodeBands.count) codeView.bands[i] = ideCodeBands[i];
    if (i < ideCodeCarets.count) codeView.carets[i] = ideCodeCarets[i];
    if (i < ideCodeColours.count) codeView.colours[i] = ideCodeColours[i];
}

[Threads(32)]
void WriteReport(uint i)
{
    ideCodeEvents[i] = codeView.events[i];
    if (i >= codeView.Views) return;
    codeView.CodeState st = codeView.states[i];
    ideCodeState[i * 2] = uint4(st.number, st.scrollAck, asuint(st.top), asuint(st.left));
    ideCodeState[i * 2 + 1] = uint4(st.hoverLine, st.hoverColumn, asuint(st.hoverTop), st.held);
}
