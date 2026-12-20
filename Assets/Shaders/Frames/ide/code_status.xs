module ide.code_status;
use engine.text as text;
use ide.code_singletons;
use ide.code_words;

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
    if (ideCodeStatus.count < 9u) return;
    uint4 head = ideCodeStatus[0];
    text.textClear(t);
    for (uint k = 0u; k < min(head.x, 128u); k++) text.textPut(t, charAt(ideCodeStatus[1u + (k >> 4)], k));
    t.colour = float4(float(head.y & 0xFFu), float((head.y >> 8) & 0xFFu), float((head.y >> 16) & 0xFFu), float(head.y >> 24)) / 255.0;
}

/// "line 12, col 4"
void SayPlace(ref text.Text t, CaretPlace)
{
    if (ideCodeStatus.count < 1u) return;
    uint4 head = ideCodeStatus[0];
    text.textClear(t);
    if (head.z == 0u) return;
    text.textAdd(t, "line ");
    text.textUint(t, head.z);
    text.textAdd(t, ", col ");
    text.textUint(t, head.w);
}
