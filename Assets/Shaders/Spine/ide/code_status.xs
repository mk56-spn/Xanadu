module ide.code_status;
use engine.text;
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

void SayStatus(ref Text t, StatusWords)
{
    if (ideCodeStatus.count < 9u) return;
    uint4 head = ideCodeStatus[0];
    Text now = t;
    textClear(now);
    for (uint k = 0u; k < min(head.x, 128u); k++) textPut(now, charAt(ideCodeStatus[1u + (k >> 4)], k));
    now.colour = float4(float(head.y & 0xFFu), float((head.y >> 8) & 0xFFu), float((head.y >> 16) & 0xFFu), float(head.y >> 24)) / 255.0;
    if (!sameText(now, t) || any(now.colour != t.colour)) t = now;
}

/// "line 12, col 4"
void SayPlace(ref Text t, CaretPlace)
{
    if (ideCodeStatus.count < 1u) return;
    uint4 head = ideCodeStatus[0];
    Text now = t;
    textClear(now);
    if (head.z != 0u) {
        putWord(now, 0x656E696Cu);
        putWord(now, 0x20u);
        putNumber(now, head.z);
        putWord(now, 0x6F63202Cu);
        putWord(now, 0x206Cu);
        putNumber(now, head.w);
    }
    if (!sameText(now, t)) t = now;
}
