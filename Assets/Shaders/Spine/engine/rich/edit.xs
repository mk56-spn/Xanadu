module engine.rich.edit;
use engine.input;
use engine.sound;
use engine.rich.rich;
use engine.rich.layout;

// An editable text field, on the GPU: a rich text that also wears `TextEdit`.
//
// The field's text is `length` bytes of the `richBytes` pool from byte `at`, kept as markup that reads as itself: a
// typed `[` is stored as `[lb]` and a `]` as `[rb]`, so brackets never open tags and the bytes can be copied into
// any other rich text as they are (a chat log, a greeting). Everything else about the look is the RichText's: its
// face (the mono strip, Source Sans shaped, the code face), size, colour and box. While the text is empty the
// RichText shows the hint instead (`hintLength` bytes of markup from `hint`; give one, a space will do, or an empty
// field has no glyph to put the caret by).
//
// The field with the `TextFocus` tag takes the keyboard (a click inside a field gives it the tag, a click outside
// or Escape takes it away). `text_point` runs after rich_layout: the click and drag that place the caret and the
// selection (shift+click extends it, a double click takes a word, a triple the whole text), found from the glyphs
// laid this frame (RichGlyph.source names the byte each came from); then it paints the selection into the glyphs'
// backgrounds and adds the blinking caret as one more background quad at the end of the mesh. `text_keys` types:
// US layout from scancodes (shift, caps lock), backspace and delete, left/right/home/end, ctrl for words and
// ctrl+A, shift with any move to select, and a held key repeats. Its edits show the next frame, caret and text
// together. Enter adds `TextSubmitted`: the text is a submission until it is edited again or whoever takes it
// removes the tag (misc/text_input's chat clears the field and does).
//
// A system can type too, as a test or a demo does: after text_typed, put scancodes (| TextShift, | TextCtrl) in
// text_keys.typed[1..16] and their count in text_keys.typed[0]; the focused field types them the next frame.

/// The field the keyboard types into.
public tag TextFocus;
/// Enter was pressed on the field: its text is a submission (until edited again or the tag is taken).
public tag TextSubmitted;

/// What a field holds and where it is: its text (escaped markup, `length` bytes of richBytes from byte `at`, room for
/// `room`; `at` a multiple of 4), the characters it takes at most (0: as many as the room holds), the hint shown while
/// it is empty, the caret and the other end of the selection (bytes from `at`; equal: nothing selected), how far
/// round its DrawRect a click still lands on it, the caret's and selection's colours, the sound a typed key ticks
/// (a Sound… + 1; 0 silent). The rest is kept by text_point and text_keys.
public component TextEdit {
    uint at;
    uint room;
    uint length;
    uint most = 0u;
    uint hint = 0u;
    uint hintLength = 0u;
    uint caret = 0u;
    uint anchor = 0u;
    float pad = 12.0;
    float4 caretColour = float4(1.0, 1.0, 1.0, 0.95);
    float4 selectColour = float4(0.35, 0.55, 1.0, 0.45);
    uint voice = 0u;
    float moved;        // seconds since the caret moved or the text changed (it shows solid, then blinks)
    uint key;           // the key repeating while held, 0 none
    float repeatAt;     // seconds until it types again
    uint caps;          // caps lock, toggled by its key (off at the start: SDL sends no lock state)
    uint drag;          // the pointer went down inside and is still held: the caret follows it
    float clickAt;      // seconds since the last click inside
    uint clicks;        // clicks in a row (2: a word, 3: everything)
}

/// Bits on a typed scancode in text_keys.typed: shift or ctrl held.
public const uint TextShift = 0x100u;
public const uint TextCtrl = 0x200u;

/// Seconds a held key waits before it repeats, and between repeats.
public const float TextRepeatDelay = 0.42;
public const float TextRepeatEvery = 1.0 / 30.0;

// What a key did (textKey).
static const uint TextChanged = 1u;
static const uint TextMoved = 2u;
static const uint TextSubmit = 4u;
static const uint TextBlur = 8u;

// US layout, scancodes 30..56 (digits, then Return Escape Backspace Tab, Space, punctuation), plain and shifted,
// and the keypad's 84..99 (num lock taken as on).
static const uint TextKeysPlain[27] = { 49u, 50u, 51u, 52u, 53u, 54u, 55u, 56u, 57u, 48u, 0u, 0u, 0u, 0u, 32u, 45u, 61u, 91u, 93u, 92u, 35u, 59u, 39u, 96u, 44u, 46u, 47u };
static const uint TextKeysShift[27] = { 33u, 64u, 35u, 36u, 37u, 94u, 38u, 42u, 40u, 41u, 0u, 0u, 0u, 0u, 32u, 95u, 43u, 123u, 125u, 124u, 126u, 58u, 34u, 126u, 60u, 62u, 63u };
static const uint TextKeysPad[16] = { 47u, 42u, 45u, 43u, 0u, 49u, 50u, 51u, 52u, 53u, 54u, 55u, 56u, 57u, 48u, 46u };

/// The character a key types (US layout), 0 for none.
uint textChar(uint code, bool shift, bool caps)
{
    if (code >= 4u && code <= 29u) return (shift != caps ? 65u : 97u) + code - 4u;
    if (code >= 30u && code <= 56u) return shift ? TextKeysShift[code - 30u] : TextKeysPlain[code - 30u];
    if (code >= 84u && code <= 99u) return TextKeysPad[code - 84u];
    return 0u;
}

/// Whether a key does anything in a field (modifiers and caps lock don't), and whether holding it repeats.
bool textActs(uint code) { return (code >= 4u && code <= 56u) || (code >= 74u && code <= 82u) || (code >= 84u && code <= 99u); }
bool textRepeats(uint code) { return textActs(code) && code != KeyReturn && code != KeyEscape && code != KeyPadEnter; }

/// The byte after the character at `p` (an `[lb]` or `[rb]` is one character), and the one before it.
uint textNext(uint* bytes, uint at, uint length, uint p)
{
    if (p >= length) return length;
    uint c = richByte(bytes, at + p);
    uint step = c == 91u ? 4u : c >= 0xF0u ? 4u : c >= 0xE0u ? 3u : c >= 0xC0u ? 2u : 1u;
    return min(p + step, length);
}

uint textPrev(uint* bytes, uint at, uint p)
{
    if (p == 0u) return 0u;
    if (p >= 4u && richByte(bytes, at + p - 1u) == 93u) return p - 4u;
    uint q = p - 1u;
    for (uint k = 0u; k < 3u && q > 0u && (richByte(bytes, at + q) & 0xC0u) == 0x80u; k++) q--;
    return q;
}

bool textSpaceAt(uint* bytes, uint at, uint p) { return richByte(bytes, at + p) == 32u; }

/// The start of the word before `p`, and the end of the word after it (spaces skipped first).
uint textWordPrev(uint* bytes, uint at, uint p)
{
    for (uint k = 0u; k < 1024u && p > 0u && textSpaceAt(bytes, at, textPrev(bytes, at, p)); k++) p = textPrev(bytes, at, p);
    for (uint k = 0u; k < 1024u && p > 0u && !textSpaceAt(bytes, at, textPrev(bytes, at, p)); k++) p = textPrev(bytes, at, p);
    return p;
}

uint textWordNext(uint* bytes, uint at, uint length, uint p)
{
    for (uint k = 0u; k < 1024u && p < length && textSpaceAt(bytes, at, p); k++) p = textNext(bytes, at, length, p);
    for (uint k = 0u; k < 1024u && p < length && !textSpaceAt(bytes, at, p); k++) p = textNext(bytes, at, length, p);
    return p;
}

/// Characters in the field's text.
uint textChars(uint* bytes, uint at, uint length)
{
    uint n = 0u, p = 0u;
    for (uint k = 0u; k < 4096u && p < length; k++) { p = textNext(bytes, at, length, p); n++; }
    return n;
}

/// Takes bytes [lo, hi) out of the text; the caret ends where they were.
void textCut(uint* bytes, inout TextEdit ed, uint lo, uint hi)
{
    uint gone = hi - lo;
    for (uint p = hi; p < ed.length; p++) richPut(bytes, ed.at + p - gone, richByte(bytes, ed.at + p));
    ed.length -= gone;
    ed.caret = lo;
    ed.anchor = lo;
}

/// Puts a character in at the caret, a bracket as its escape; false when it would pass the room or `most`.
bool textInsert(uint* bytes, inout TextEdit ed, uint c)
{
    uint size = (c == 91u || c == 93u) ? 4u : 1u;
    if (ed.length + size > ed.room) return false;
    if (ed.most != 0u && textChars(bytes, ed.at, ed.length) >= ed.most) return false;
    for (uint p = ed.length; p > ed.caret; p--) richPut(bytes, ed.at + p - 1u + size, richByte(bytes, ed.at + p - 1u));
    if (size == 4u) {
        richPut(bytes, ed.at + ed.caret, 91u);
        richPut(bytes, ed.at + ed.caret + 1u, c == 91u ? 108u : 114u);
        richPut(bytes, ed.at + ed.caret + 2u, 98u);
        richPut(bytes, ed.at + ed.caret + 3u, 93u);
    } else richPut(bytes, ed.at + ed.caret, c);
    ed.length += size;
    ed.caret += size;
    ed.anchor = ed.caret;
    return true;
}

/// One key on the field: what it did (TextChanged, TextMoved, TextSubmit, TextBlur).
uint textKey(uint* bytes, inout TextEdit ed, uint code, bool shift, bool ctrl)
{
    uint lo = min(ed.caret, ed.anchor), hi = max(ed.caret, ed.anchor);
    if (code == KeyReturn || code == KeyPadEnter) return TextSubmit;
    if (code == KeyEscape) return TextBlur;
    if (code == KeyBackspace || code == KeyDelete) {
        if (hi > lo) { textCut(bytes, ed, lo, hi); return TextChanged; }
        uint to = code == KeyBackspace
            ? (ctrl ? textWordPrev(bytes, ed.at, ed.caret) : textPrev(bytes, ed.at, ed.caret))
            : (ctrl ? textWordNext(bytes, ed.at, ed.length, ed.caret) : textNext(bytes, ed.at, ed.length, ed.caret));
        if (to == ed.caret) return 0u;
        textCut(bytes, ed, min(to, ed.caret), max(to, ed.caret));
        return TextChanged;
    }
    if (code >= KeyHome && code <= KeyUp) {
        uint to = ed.caret;
        if (code == KeyHome || code == KeyUp || code == KeyPageUp) to = 0u;
        else if (code == KeyEnd || code == KeyDown || code == KeyPageDown) to = ed.length;
        else if (!shift && hi > lo) to = code == KeyLeft ? lo : hi;
        else if (code == KeyLeft) to = ctrl ? textWordPrev(bytes, ed.at, ed.caret) : textPrev(bytes, ed.at, ed.caret);
        else to = ctrl ? textWordNext(bytes, ed.at, ed.length, ed.caret) : textNext(bytes, ed.at, ed.length, ed.caret);
        ed.caret = to;
        if (!shift) ed.anchor = to;
        return TextMoved;
    }
    if (ctrl) {
        if (code == KeyA) { ed.anchor = 0u; ed.caret = ed.length; return TextMoved; }
        return 0u;
    }
    uint c = textChar(code, shift, ed.caps != 0u);
    if (c == 0u) return 0u;
    uint did = 0u;
    if (hi > lo) { textCut(bytes, ed, lo, hi); did = TextChanged; }
    return textInsert(bytes, ed, c) ? TextChanged : did;
}

/// What the RichText shows: the text, or the hint while it is empty.
void textShow(inout RichText t, TextEdit ed)
{
    bool hinted = ed.length == 0u && ed.hintLength > 0u;
    t.first = hinted ? ed.hint : ed.at;
    t.count = hinted ? ed.hintLength : ed.length;
}

/// The byte a point lands nearest, from the glyphs laid (the first `n` of the mesh, one layer): the line under it,
/// then the closest edge of a glyph on that line. A wrapped line's last space puts the caret before it.
uint textHit(RichGlyph* gs, uint n, uint length, float2 p)
{
    if (n == 0u || length == 0u) return 0u;
    float top = gs[0].lineTop, near = 1e9;
    for (uint k = 0u; k < n; k++) {
        RichGlyph g = gs[k];
        float dy = p.y < g.lineTop ? g.lineTop - p.y : max(p.y - (g.lineTop + g.lineHeight), 0.0);
        if (dy < near - 0.01) { near = dy; top = g.lineTop; }
    }
    uint best = length;
    float bestDx = 1e9;
    for (uint k = 0u; k < n; k++) {
        RichGlyph g = gs[k];
        if (abs(g.lineTop - top) > 0.5) continue;
        bool lastOnLine = k + 1u >= n || abs(gs[k + 1u].lineTop - top) > 0.5;
        uint end = k + 1u < n ? gs[k + 1u].source : length;
        if (lastOnLine && k + 1u < n && (g.flags & RichSpace) != 0u) end = g.source;
        float dx = abs(p.x - g.at.x);
        if (dx < bestDx) { bestDx = dx; best = g.source; }
        dx = abs(p.x - (g.at.x + g.advance));
        if (dx < bestDx) { bestDx = dx; best = end; }
    }
    return min(best, length);
}

/// Where the caret before byte `b` stands: x, its line's top and height, and the em there.
float4 textPlace(RichGlyph* gs, uint n, uint length, uint b)
{
    RichGlyph first = gs[0];
    if (length == 0u || b < first.source) return float4(first.at.x, first.lineTop, first.lineHeight, first.size);
    for (uint k = 0u; k < n; k++) {
        RichGlyph g = gs[k];
        uint end = k + 1u < n ? gs[k + 1u].source : length;
        if (g.source == b) return float4(g.at.x, g.lineTop, g.lineHeight, g.size);
        if (g.source < b && b < end)    // inside a ligature (or a cluster), or a wrap's dropped space after it
            return float4(g.at.x + g.advance * float(b - g.source) / float(end - g.source), g.lineTop, g.lineHeight, g.size);
    }
    RichGlyph last = gs[n - 1u];
    return float4(last.at.x + last.advance, last.lineTop, last.lineHeight, last.size);
}

/// The word round byte `p`: its start and end.
uint2 textWordAt(uint* bytes, uint at, uint length, uint p)
{
    uint lo = p, hi = p;
    for (uint k = 0u; k < 1024u && lo > 0u && !textSpaceAt(bytes, at, textPrev(bytes, at, lo)); k++) lo = textPrev(bytes, at, lo);
    for (uint k = 0u; k < 1024u && hi < length && !textSpaceAt(bytes, at, hi); k++) hi = textNext(bytes, at, length, hi);
    return uint2(lo, hi);
}

/// Each frame, each field, after it is laid: focus and the caret from the pointer, then the selection and the caret
/// painted into the glyphs just laid.
system text_point
    after rich_layout
    each entity e (inout TextEdit ed, inout RichText t, in DrawRect r)
{
    ed.moved += dt;
    ed.clickAt += dt;
    uint* bytes = richBytes.slot(0u);
    bool focused = has<TextFocus>(e);
    // a field's mesh is its own each frame (RichOwnMesh): painting a kept text's glyphs would stay painted
    bool own = has<RichOwnMesh>(e);
    if (!own) add RichOwnMesh to e;
    bool mesh = own && has<DynamicMesh>(e);
    DynamicMesh m = (DynamicMesh)0;
    if (mesh) m = get<DynamicMesh>(e.id);
    RichGlyph* gs = (RichGlyph*)m.base;
    uint n = mesh ? m.count / 3u : 0u;
    uint laid = ed.length == 0u ? 0u : n;      // a hint's glyphs place nothing

    uint input = input_ingest.state[0];
    if (input != 0u && has<Pointer>(input - 1u)) {
        Pointer p = get<Pointer>(input - 1u);
        KeyBits k = get<KeyBits>(input - 1u);
        bool shift = keyHeld(k, KeyLeftShift) || keyHeld(k, KeyRightShift);
        float4 box = r.rect + float4(-ed.pad, -ed.pad, 2.0 * ed.pad, 2.0 * ed.pad);
        bool inside = all(p.at >= box.xy) && all(p.at < box.xy + box.zw);
        if ((p.pressed & 1u) != 0u) {
            if (inside) {
                if (!focused) add TextFocus to e;
                focused = true;
                uint hit = textHit(gs, laid, ed.length, p.at);
                ed.clicks = ed.clickAt < 0.4 && ed.clicks < 3u ? ed.clicks + 1u : 1u;
                ed.clickAt = 0.0;
                if (ed.clicks == 2u) { uint2 w = textWordAt(bytes, ed.at, ed.length, hit); ed.anchor = w.x; ed.caret = w.y; }
                else if (ed.clicks == 3u) { ed.anchor = 0u; ed.caret = ed.length; }
                else { ed.caret = hit; if (!shift) ed.anchor = hit; }
                ed.drag = 1u;
                ed.moved = 0.0;
            } else {
                if (focused) remove TextFocus from e;
                focused = false;
                ed.drag = 0u;
            }
        } else if (ed.drag != 0u && (p.held & 1u) != 0u && ed.clicks == 1u) {
            uint hit = textHit(gs, laid, ed.length, p.at);
            if (hit != ed.caret) { ed.caret = hit; ed.moved = 0.0; }
        }
        if ((p.held & 1u) == 0u) ed.drag = 0u;
    }
    ed.caret = min(ed.caret, ed.length);
    ed.anchor = min(ed.anchor, ed.length);
    textShow(t, ed);

    // No `return` past here: an entity system writes its inout columns back only when its body runs to the end.
    // the selection: its glyphs' backgrounds (the first layer of the mesh)
    uint lo = min(ed.caret, ed.anchor), hi = max(ed.caret, ed.anchor);
    if (laid > 0u && hi > lo) {
        for (uint k = 0u; k < laid; k++) {
            if (gs[k].source >= lo && gs[k].source < hi) gs[k].back = ed.selectColour;
        }
    }

    // the caret: one more background quad after every layer (the spare row RichOwnMesh leaves), so it draws over
    // the text; solid while it moves
    if (n > 0u && focused) {
        float4 place = textPlace(gs, n, ed.length, ed.caret);
        float since = max(ed.moved - 0.5, 0.0);
        float blink = ed.moved < 0.5 ? 1.0 : saturate(cos(since * 6.2831853 / 1.06) * 2.5 + 0.5);
        float wide = max(2.0, place.w * 0.07);
        RichGlyph c = gs[0];
        c.at = float2(place.x - wide * 0.5, place.y + place.z);
        c.size = place.w;
        c.code = 32u;
        c.lineTop = place.y + place.z * 0.1;
        c.lineHeight = place.z * 0.8;
        c.advance = wide;
        c.index = n;
        c.flags = RichSpace;
        c.link = 0u;
        c.revealAt = -1e6;
        c.back = float4(ed.caretColour.rgb, ed.caretColour.a * blink);
        c.source = ed.caret;
        gs[3u * n] = c;
        at<DynamicMesh>(e.id)->count = 3u * n + 1u;
    }
}

/// Each frame, the focused field: the keys pressed this frame (and a held one repeating), and keys a system typed.
system text_keys
    after text_point
    each entity e (inout TextEdit ed, inout RichText t) with TextFocus
{
    list uint typed[17];   // [0] how many, then a scancode each (| TextShift | TextCtrl); emptied by text_typed

    uint* bytes = richBytes.slot(0u);
    uint did = 0u;
    uint input = input_ingest.state[0];
    if (input != 0u && has<KeyBits>(input - 1u)) {
        KeyBits k = get<KeyBits>(input - 1u);
        bool shift = keyHeld(k, KeyLeftShift) || keyHeld(k, KeyRightShift);
        bool ctrl = keyHeld(k, KeyLeftCtrl) || keyHeld(k, KeyRightCtrl);
        if (keyPressed(k, KeyCapsLock)) ed.caps ^= 1u;
        bool fresh = false;
        for (uint w = 0u; w < 8u; w++) {
            uint bits = w < 4u ? k.pressed[w] : k.pressedHigh[w - 4u];
            for (uint q = 0u; q < 32u && bits != 0u; q++) {
                uint code = w * 32u + firstbitlow(bits);
                bits &= bits - 1u;
                if (!textActs(code)) continue;
                did |= textKey(bytes, ed, code, shift, ctrl);
                ed.key = textRepeats(code) ? code : 0u;
                ed.repeatAt = TextRepeatDelay;
                fresh = true;
            }
        }
        if (ed.key != 0u && !keyHeld(k, ed.key)) ed.key = 0u;
        if (ed.key != 0u && !fresh) {
            ed.repeatAt -= dt;
            for (uint q = 0u; q < 4u && ed.repeatAt <= 0.0; q++) {
                did |= textKey(bytes, ed, ed.key, shift, ctrl);
                ed.repeatAt += TextRepeatEvery;
            }
            ed.repeatAt = max(ed.repeatAt, 0.0);
        }
    }
    uint fed = min(typed[0], 16u);
    for (uint q = 0u; q < fed; q++) {
        uint v = typed[1u + q];
        did |= textKey(bytes, ed, v & 0xFFu, (v & TextShift) != 0u, (v & TextCtrl) != 0u);
    }

    if (did != 0u) ed.moved = 0.0;
    if ((did & TextSubmit) != 0u) {
        if (!has<TextSubmitted>(e)) add TextSubmitted to e;
    } else if ((did & TextChanged) != 0u && has<TextSubmitted>(e)) remove TextSubmitted from e;
    if ((did & TextChanged) != 0u && ed.voice != 0u) soundPlay(ed.voice - 1u, 0.25, 0.95 + 0.1 * richHash(ed.length, e.id));
    if ((did & TextBlur) != 0u) remove TextFocus from e;
    textShow(t, ed);
}

/// One thread: the keys systems typed this frame are spent.
system text_typed
    after text_keys
    once
{
    text_keys.typed[0] = 0u;
}
