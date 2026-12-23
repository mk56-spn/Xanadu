module engine.rich.edit;
using engine.input;
using engine.typing;
using engine.rich.rich as rich;
using engine.rich.glyphs;

// Editable rich text: a text of any Unicode, wrapped and drawn from the fonts, that takes the keyboard.
//
//     prefab Note : edit.TextArea { edit.RichEdit(multiline: true); DrawRect(float4(100, 100, 600, 300)); DrawOrder(2); }
//     void Frame() { …; rich.Update(); edit.Update(); SendNote(); }
//     void SendNote(edit.TextSubmitted submitted) { … }
//
// The field's markup is its text: a typed '[' or ']' is stored as [lb] or [rb], so brackets never open tags. Give it plain
// text; a caret can't step through other tags. A click focuses the field, drag, double and triple click select. Arrows,
// Home, End, Backspace and Delete, with Ctrl by words and Shift selecting; Ctrl+A, C, X and V. Enter submits; in a
// multiline field it breaks the line and Ctrl+Enter submits. Escape or a click outside lets go.

/// `caret` and `anchor` are bytes of the markup; the selection is between them.
public component RichEdit {
    bool multiline;
    uint maxLength = 2048;      // bytes of markup
    uint caret;
    uint anchor;
    uint clicks;                // clicks in a row: 2 selects a word, 3 everything
    bool dragging;
    float clickedAt;
    float movedAt;              // when the caret last moved: it shows solid, then blinks
}

/// The field the keyboard types into.
public tag TextFocus;

public prefab TextArea : rich.LongRichText { RichEdit; }

/// The user changed a field's text.
public event TextEdited { Entity text; }
/// Enter was pressed on a field.
public event TextSubmitted { Entity text; }

/// The focused field's caret and selection, drawn as rects.
tag Marks;
prefab EditMarks { Marks; DynamicMesh; DrawOrder(0); }
singleton TextMarks : EditMarks { }
singleton Typing { bool wanted; bool on; }

struct EditRect { float4 rect; uint colour; };

const uint MostRects = 128;
const float DoubleClickTime = 0.35;
const float FieldPad = 8;

/// The fields have the keyboard and pointer, and the focused one's caret is drawn. Call it after rich.Update.
public void Update()
{
    ClearMarks();
    FocusText();
    EditText();
    SetTyping();
}

void ClearMarks()
{
    TextMarks.DynamicMesh.count = 0;
    Typing.wanted = false;
}

/// A click inside a field gives it the focus, a click outside takes it.
void FocusText(Entity e, RichEdit, in DrawRect r)
{
    if ((Pointer.pressed & 1) == 0) return;
    float2 p = Pointer.position - r.rect.xy;
    bool inside = all(p >= -FieldPad) && all(p < r.rect.zw + FieldPad);
    cmd.Set(e, TextFocus, inside);
}

/// Turns typing on while a field has the focus, leaving it to others otherwise.
void SetTyping()
{
    if (Typing.wanted == Typing.on) return;
    Typing.on = Typing.wanted;
    setTyping(Typing.on);
}

uint byteAt(rich.LongMarkup* m, uint i) { return (m->words[i >> 2] >> ((i & 3) * 8)) & 0xFF; }

void putAt(rich.LongMarkup* m, uint i, uint b)
{
    uint shift = (i & 3) * 8;
    m->words[i >> 2] = (m->words[i >> 2] & ~(0xFF << shift)) | (b << shift);
}

/// The bytes the character starting with `lead` takes: an [lb] or [rb] is one character.
uint widthOf(uint lead) { return lead == '[' || lead >= 0xF0 ? 4 : lead >= 0xE0 ? 3 : lead >= 0xC0 ? 2 : 1; }

uint nextPosition(rich.LongMarkup* m, uint p) { return p >= m->length ? m->length : min(p + widthOf(byteAt(m, p)), m->length); }

uint previousPosition(rich.LongMarkup* m, uint p)
{
    if (p == 0) return 0;
    if (p >= 4 && byteAt(m, p - 1) == ']' && byteAt(m, p - 4) == '[') return p - 4;
    uint q = p - 1;
    for (uint k = 0; k < 3 && q > 0 && (byteAt(m, q) & 0xC0) == 0x80; k++) q--;
    return q;
}

bool spaceAt(rich.LongMarkup* m, uint p) { uint c = byteAt(m, p); return c == ' ' || c == '\n'; }

uint wordStart(rich.LongMarkup* m, uint p)
{
    while (p > 0 && spaceAt(m, previousPosition(m, p))) p = previousPosition(m, p);
    while (p > 0 && !spaceAt(m, previousPosition(m, p))) p = previousPosition(m, p);
    return p;
}

uint wordEnd(rich.LongMarkup* m, uint p)
{
    while (p < m->length && spaceAt(m, p)) p = nextPosition(m, p);
    while (p < m->length && !spaceAt(m, p)) p = nextPosition(m, p);
    return p;
}

/// The code point of the character at byte `p`.
uint characterAt(rich.LongMarkup* m, uint p)
{
    uint c = byteAt(m, p);
    if (c == '[') return byteAt(m, p + 1) == 'l' ? '[' : ']';
    if (c < 0x80) return c;
    uint n = widthOf(c);
    uint point = c & (0x7F >> n);
    for (uint k = 1; k < n; k++) point = (point << 6) | (byteAt(m, p + k) & 0x3F);
    return point;
}

/// Takes out the selection; the caret ends where it was. False with nothing selected.
bool removeSelection(rich.LongMarkup* m, inout RichEdit ed)
{
    uint lo = min(ed.caret, ed.anchor), hi = max(ed.caret, ed.anchor);
    ed.caret = lo;
    ed.anchor = lo;
    if (hi == lo) return false;
    for (uint p = hi; p < m->length; p++) putAt(m, p - (hi - lo), byteAt(m, p));
    m->length -= hi - lo;
    return true;
}

/// Puts a character in at the caret; false when it would pass the field's room.
bool insertCharacter(rich.LongMarkup* m, inout RichEdit ed, uint point)
{
    rich.Markup one;
    one.length = 0;
    rich.addTextCharacter(one, point);
    uint size = one.length;
    if (m->length + size > min(ed.maxLength, rich.MaxLongMarkupBytes)) return false;
    for (uint p = m->length; p > ed.caret; p--) putAt(m, p - 1 + size, byteAt(m, p - 1));
    for (uint k = 0; k < size; k++) putAt(m, ed.caret + k, (one.words[k >> 2] >> ((k & 3) * 8)) & 0xFF);
    m->length += size;
    ed.caret += size;
    ed.anchor = ed.caret;
    return true;
}

/// The byte a point (from the text's rect) lands nearest, from the laid glyphs: on the line under it, the closest edge of
/// a glyph. A wrapped line's last space puts the caret before it.
uint hitByte(RichGlyph* glyphs, uint count, uint length, float2 p)
{
    if (count == 0) return length;
    float top = glyphs[0].lineTop, near = 1e9;
    for (uint k = 0; k < count; k++) {
        float lineTop = glyphs[k].lineTop;
        float lh = glyphLineHeight(glyphs[k]);
        float away = p.y < lineTop ? lineTop - p.y : max(p.y - (lineTop + lh), 0);
        if (away < near - 0.01) { near = away; top = lineTop; }
    }
    uint best = length;
    float bestAway = 1e9;
    for (uint k = 0; k < count; k++) {
        if (abs(glyphs[k].lineTop - top) > 0.5) continue;
        uint src = glyphSource(glyphs[k]);
        bool lastOnLine = k + 1 >= count || abs(glyphs[k + 1].lineTop - top) > 0.5;
        uint end = k + 1 < count ? glyphSource(glyphs[k + 1]) : length;
        if (lastOnLine && k + 1 < count && (glyphFlags(glyphs[k]) & GlyphSpace) != 0) end = src;
        float away = abs(p.x - glyphs[k].at.x);
        if (away < bestAway) { bestAway = away; best = src; }
        away = abs(p.x - (glyphs[k].at.x + glyphAdvance(glyphs[k])));
        if (away < bestAway) { bestAway = away; best = end; }
    }
    return min(best, length);
}

/// Where the caret before byte `b` stands: x, its line's top and height, from the text's rect.
float3 caretPlace(rich.LongMarkup* m, RichGlyph* glyphs, uint count, uint b, float emptyX, float emptyHeight)
{
    if (count == 0) return float3(emptyX, 0, emptyHeight);
    uint last = count - 1;
    uint lastSrc = glyphSource(glyphs[last]);
    float lastLh = glyphLineHeight(glyphs[last]);
    if (b > lastSrc) {
        uint breaks = 0;
        for (uint p = lastSrc; p < b; p = nextPosition(m, p)) if (byteAt(m, p) == '\n') breaks++;
        if (breaks > 0)
            return float3(emptyX, glyphs[last].lineTop + breaks * lastLh, lastLh);
    }
    for (uint k = 0; k < count; k++) {
        uint from = glyphSource(glyphs[k]), end = k + 1 < count ? glyphSource(glyphs[k + 1]) : m->length;
        float lh = glyphLineHeight(glyphs[k]);
        if (b <= from) return float3(glyphs[k].at.x, glyphs[k].lineTop, lh);
        if (b < end)
            return float3(glyphs[k].at.x + glyphAdvance(glyphs[k]) * float(b - from) / float(end - from), glyphs[k].lineTop, lh);
    }
    return float3(glyphs[last].at.x + glyphAdvance(glyphs[last]), glyphs[last].lineTop, lastLh);
}

/// The pointer and keys of the focused field, then its caret and selection.
void EditText(Entity e, TextFocus, ref RichEdit ed, in rich.RichState s, in rich.RichStyle style, in DrawRect r, in DrawOrder order)
{
    Typing.wanted = true;
    rich.LongMarkup* m = at<rich.LongMarkup>(e);
    RichGlyph* glyphs = richGlyphs.slot(0) + s.first;
    uint count = s.glyphs;
    float emptyHeight = style.size * 1.424 * style.lineSpacing;
    float emptyX = style.align == rich.RichCentre ? r.rect.z * 0.5 : style.align == rich.RichRight ? r.rect.z : 0;
    ed.caret = min(ed.caret, m->length);
    ed.anchor = min(ed.anchor, m->length);
    uint oldCaret = ed.caret;
    bool shift = keyHeld(KeyLeftShift) || keyHeld(KeyRightShift), ctrl = keyHeld(KeyLeftCtrl) || keyHeld(KeyRightCtrl);

    float2 p = Pointer.position - r.rect.xy;
    if ((Pointer.pressed & 1) != 0 && all(p >= -FieldPad) && all(p < r.rect.zw + FieldPad)) {
        uint hit = hitByte(glyphs, count, m->length, p);
        ed.clicks = time - ed.clickedAt < DoubleClickTime && ed.clicks < 3 ? ed.clicks + 1 : 1;
        ed.clickedAt = time;
        ed.dragging = true;
        ed.caret = hit;
        if (!shift) ed.anchor = hit;
        if (ed.clicks == 2) { ed.anchor = wordStart(m, nextPosition(m, hit)); ed.caret = wordEnd(m, ed.anchor); }
        if (ed.clicks == 3) { ed.anchor = 0; ed.caret = m->length; }
    } else if (ed.dragging && (Pointer.held & 1) != 0 && ed.clicks == 1) ed.caret = hitByte(glyphs, count, m->length, p);
    if ((Pointer.held & 1) == 0) ed.dragging = false;

    bool edited = false;
    bool left = keyTyped(KeyLeft), right = keyTyped(KeyRight), up = keyTyped(KeyUp), down = keyTyped(KeyDown);
    bool home = keyPressed(KeyHome), end = keyPressed(KeyEnd);
    bool selected = ed.caret != ed.anchor;
    if (left || right || up || down || home || end) {
        uint to = ed.caret;
        if (left) to = ctrl ? wordStart(m, to) : selected && !shift ? min(ed.caret, ed.anchor) : previousPosition(m, to);
        if (right) to = ctrl ? wordEnd(m, to) : selected && !shift ? max(ed.caret, ed.anchor) : nextPosition(m, to);
        if (up || down) {
            float3 at = caretPlace(m, glyphs, count, ed.caret, emptyX, emptyHeight);
            to = !ed.multiline || up && at.y < 1 ? (up ? 0 : m->length)
                : hitByte(glyphs, count, m->length, float2(at.x, up ? at.y - 1 : at.y + at.z + 1));
        }
        if (home) to = 0;
        if (end) to = m->length;
        ed.caret = to;
        if (!shift) ed.anchor = to;
    }
    if (ctrl && keyPressed(KeyA)) { ed.anchor = 0; ed.caret = m->length; }
    bool cut = ctrl && keyPressed(KeyX);
    if ((cut || ctrl && keyPressed(KeyC)) && ed.caret != ed.anchor) {
        uint n = 0;
        for (uint q = min(ed.caret, ed.anchor); q < max(ed.caret, ed.anchor) && n < 64; q = nextPosition(m, q)) copyChar(n++, characterAt(m, q));
        copyChars(n);
        if (cut) edited = removeSelection(m, ed);
    }
    if (ctrl && keyPressed(KeyV)) requestPaste();
    bool backspace = keyTyped(KeyBackspace), forward = keyTyped(KeyDelete);
    if (backspace || forward) {
        if (ed.caret == ed.anchor)
            ed.anchor = backspace ? (ctrl ? wordStart(m, ed.caret) : previousPosition(m, ed.caret)) : ctrl ? wordEnd(m, ed.caret) : nextPosition(m, ed.caret);
        if (removeSelection(m, ed)) edited = true;
    }
    for (uint i = 0; i < typedText.count; i++) {
        uint point = typedText[i];
        if (point < ' ' && !(point == '\n' && ed.multiline) || point == 127) continue;
        if (removeSelection(m, ed)) edited = true;
        if (!insertCharacter(m, ed, point)) break;
        edited = true;
    }
    if (keyTyped(KeyReturn) || keyTyped(KeyPadEnter)) {
        if (ed.multiline && !ctrl) {
            if (removeSelection(m, ed)) edited = true;
            if (insertCharacter(m, ed, '\n')) edited = true;
        } else cmd.Emit(TextSubmitted(e));
    }
    if (keyPressed(KeyEscape)) cmd.Remove(e, TextFocus);
    if (edited) cmd.Emit(TextEdited(e));
    if (edited || ed.caret != oldCaret) ed.movedAt = time;

    // the selection, a rect a line, then the caret
    FrameSlice<EditRect> rects = frameArena.alloc<EditRect>(MostRects);
    uint n = 0;
    uint lo = min(ed.caret, ed.anchor), hi = max(ed.caret, ed.anchor);
    float4 line = float4(0);
    for (uint k = 0; k < count && !edited; k++) {
        if (glyphSource(glyphs[k]) < lo || glyphSource(glyphs[k]) >= hi) continue;
        float4 box = float4(glyphs[k].at.x, glyphs[k].lineTop, glyphAdvance(glyphs[k]), glyphLineHeight(glyphs[k]));
        if (line.z > 0 && abs(line.y - box.y) < 0.5) line.z = box.x + box.z - line.x;
        else {
            if (line.z > 0 && n + 1 < MostRects) rects[n++] = markRect(line, r.rect.xy, float4(0.35, 0.55, 1, 0.4));
            line = box;
        }
    }
    if (line.z > 0 && n + 1 < MostRects) rects[n++] = markRect(line, r.rect.xy, float4(0.35, 0.55, 1, 0.4));
    float since = time - ed.movedAt;
    if (since < 0.5 || frac((since - 0.5) / 1.06) > 0.5) {
        float3 at = caretPlace(m, glyphs, count, ed.caret, emptyX, emptyHeight);
        float wide = max(2, style.size * 0.07);
        rects[n++] = markRect(float4(at.x - wide * 0.5, at.y + at.z * 0.1, wide, at.z * 0.8), r.rect.xy, float4(1, 1, 1, 0.95));
    }
    rects.count = n;
    TextMarks.DynamicMesh = DynamicMesh(rects);
    TextMarks.DrawOrder = DrawOrder(order.order + 1);
}

EditRect markRect(float4 rect, float2 corner, float4 colour)
{
    EditRect r = { float4(rect.xy + corner, rect.zw), packColour(colour) };
    return r;
}

[Corners(6)]
void PlaceMark(Corner c, EditRect mark, Marks)
{
    static const float2 corners[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
    float2 uv = corners[c.index];
    c.place(mark.rect.xy + uv * mark.rect.zw, uv, (uv - 0.5) * mark.rect.zw, mark.rect.zw);
}

colour MarkLook(Marks, DynamicMesh mesh, Pixel px) { return unpackColour(mesh.at<EditRect>(px.primId).colour); }
