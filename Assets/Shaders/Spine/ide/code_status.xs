module ide.code_status;
using engine.text as text;
using ide.code_singletons;
using ide.code_text;

// The status bar below the code (Docs/engine.md §2): the compile status, and the caret's line and column. The host sends
// both every frame (`ideCodeStatus`).

/// (status length, status colour as RGBA8 with red in the low byte, caret line + 1, caret column + 1), then the status, 128
/// characters, four per uint, low byte first.
inbox uint4 ideCodeStatus[9];

/// Updates the status bar from what the host sent.
public void Update()
{
    UpdateStatusText();
    UpdateCaretPosition();
}

void UpdateStatusText(ref text.Text t, StatusText)
{
    if (ideCodeStatus.count < 9) return;
    uint4 head = ideCodeStatus[0];
    text.textClear(t);
    for (uint k = 0; k < min(head.x, 128); k++) text.textAddChar(t, charAt(ideCodeStatus[1 + (k >> 4)], k));
    t.colour = float4(float(head.y & 0xFF), float((head.y >> 8) & 0xFF), float((head.y >> 16) & 0xFF), float(head.y >> 24)) / 255;
}

/// "line 12, col 4"
void UpdateCaretPosition(ref text.Text t, CaretPosition)
{
    if (ideCodeStatus.count < 1) return;
    uint4 head = ideCodeStatus[0];
    text.textClear(t);
    if (head.z == 0) return;
    text.textAdd(t, "line ");
    text.textAdd(t, head.z);
    text.textAdd(t, ", col ");
    text.textAdd(t, head.w);
}
