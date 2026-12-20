module ide.code_status;
using engine.text as text;
using ide.code_singletons;
using ide.code_words;

// The status bar under the code (Docs/engine.md §2): the compile's words in their colour, then the caret's line and
// column. The host sends them every frame (`ideCodeStatus`); the world writes them.

/// (the words' characters, their colour as RGBA8 red low, the caret's line + 1, its column + 1), then the words, 128
/// characters, four a uint, low byte first.
inbox uint4 ideCodeStatus[9];

/// The status bar says the host's words, and where the caret is.
public void Show()
{
    SayStatus();
    SayPlace();
}

void SayStatus(ref text.Text t, StatusWords)
{
    if (ideCodeStatus.count < 9) return;
    uint4 head = ideCodeStatus[0];
    text.textClear(t);
    for (uint k = 0; k < min(head.x, 128); k++) text.textPut(t, charAt(ideCodeStatus[1 + (k >> 4)], k));
    t.colour = float4(float(head.y & 0xFF), float((head.y >> 8) & 0xFF), float((head.y >> 16) & 0xFF), float(head.y >> 24)) / 255;
}

/// "line 12, col 4"
void SayPlace(ref text.Text t, CaretPlace)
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
