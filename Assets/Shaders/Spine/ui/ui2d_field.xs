module ui.ui2d_field;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_press;
use ui.ui2d_click;
use ui.ui2d_theme;
use engine.input;
use engine.text;

// Number fields on ui2d: one to four numbers side by side (a number, a vector), each a slot of its own. The app places a
// node wearing `UiNumberField` (and a horizontal UiContainer; the library spawns the slots under it once) and sets
// `value`, `count` and `scalar` whenever it likes, unless ui2dFieldBusy says the user is at it. Dragging a slot left or
// right scrubs its number (`step` a pixel, more for bigger numbers; Shift a tenth of that, Ctrl ten times), a click types into it (the whole
// number chosen: the first key typed, or Backspace, replaces it; Enter or Tab keeps it, Tab going on to the next slot,
// Escape or a press elsewhere drops it). Every change raises UiFieldChanged with the field's numbers: the app writes them
// where they belong. Whole fields (UiFieldInt, UiFieldUInt) scrub and type whole numbers, an unsigned one never below 0.

public const uint UiFieldMost = 4u;
/// What a field's numbers are.
public const uint UiFieldFloat = 0u, UiFieldInt = 1u, UiFieldUInt = 2u;
/// Frames a field the user changed stays theirs (ui2dFieldBusy) before the app sets it again.
const uint UiFieldSettle = 90u;

/// A number field: its numbers, how many show, what they are, how far a pixel of scrub moves one, the draw order of its
/// slots (their words one above). The rest is the library's: the slot typed into + 1, the slot scrubbed + 1, whether a
/// press has moved (a scrub, not a click), the scrub's carry for whole numbers, frames since the user changed it.
public component UiNumberField {
    float4 value = float4(0.0, 0.0, 0.0, 0.0);
    uint count = 1u;
    uint scalar = 0u;
    float step = 0.01;
    uint order = 30u;
    uint typing = 0u;
    uint held = 0u;
    uint moved = 0u;
    float carry = 0.0;
    uint quiet = 1000u;
    uint built = 0u;
}

/// A field's slot (its child), and the slot's words (the slot's child).
component UiFieldSlot { uint slot; }
component UiFieldWords { uint slot; }

/// A field's numbers changed by the user: the field, its numbers, and 1 when the change is done (a scrub let go, a number
/// typed and kept), 0 while a scrub goes on.
public event UiFieldChanged[64] {
    Entity field;
    float4 value;
    uint done;
}

// [0]: 1 while a field is typed into (its owner keeps the keys from whatever else hears them); [1]: whether its number
// is still chosen whole.
pool Buffer uiFieldSt[1] { type: uint, rows: 4 };

/// Whether the user is at `field` (scrubbing, typing, or changed it a moment ago): the app leaves its numbers alone.
public bool ui2dFieldBusy(Entity field)
{
    if (!has<UiNumberField>(field)) return false;
    UiNumberField f = get<UiNumberField>(field);
    return f.typing != 0u || f.held != 0u || f.quiet < UiFieldSettle;
}
/// Whether any field is typed into.
public bool ui2dFieldTyping() { return uiFieldSt[0] != 0u; }

/// A number the way a field shows it.
void fieldWrite(inout TextLine t, float v, uint scalar)
{
    if (scalar != UiFieldFloat) {
        if (v < 0.0) { textPut(t, 45u); v = -v; }
        textUint(t, uint(round(v)));
        return;
    }
    float a = abs(v);
    textFixed(t, v, a >= 10000.0 ? 1u : a >= 100.0 ? 2u : 3u);
}

/// What a key types into a number (0 for none): digits, the point and the minus.
uint fieldChar(uint code)
{
    if (code >= Key1 && code <= Key1 + 9u) return code == Key1 + 9u ? 48u : 49u + code - Key1;
    if (code == 45u) return 45u;   // -
    if (code == 55u) return 46u;   // .
    return 0u;
}

/// Character `i` of `t`.
uint fieldAt(TextLine t, uint i) { return (t.chars[i >> 4u][(i >> 2u) & 3u] >> ((i & 3u) * 8u)) & 0xFFu; }

/// The number a line of typing holds (its last character, the caret, left out); NaN when it holds none.
float fieldParse(TextLine t)
{
    uint n = t.count > 0u ? t.count - 1u : 0u;
    float sign = 1.0, whole = 0.0, part = 0.0, scale = 1.0;
    bool point = false, any = false;
    for (uint i = 0u; i < n; i++) {
        uint c = fieldAt(t, i);
        if (c == 45u && i == 0u) { sign = -1.0; continue; }
        if (c == 46u && !point) { point = true; continue; }
        if (c < 48u || c > 57u) return asfloat(0x7FC00000u);
        any = true;
        if (point) { scale *= 0.1; part += float(c - 48u) * scale; }
        else whole = whole * 10.0 + float(c - 48u);
    }
    return any ? sign * (whole + part) : asfloat(0x7FC00000u);
}

/// `v` with number `i` made `x`.
float4 fieldWith(float4 v, uint i, float x)
{
    return float4(i == 0u ? x : v.x, i == 1u ? x : v.y, i == 2u ? x : v.z, i == 3u ? x : v.w);
}

/// Number `i` of `v`.
float fieldOf(float4 v, uint i) { return i == 0u ? v.x : i == 1u ? v.y : i == 2u ? v.z : v.w; }

/// `v` kept to what `scalar` holds.
float fieldKeep(float v, uint scalar)
{
    if (scalar == UiFieldFloat) return v;
    float r = round(v);
    return scalar == UiFieldUInt ? max(r, 0.0) : r;
}

// The slots, once a field: four, those past `count` hidden.
system ui2d_field_build
    after ui2d_settle
    each entity e (inout UiNumberField f)
{
    if (f.built != 0u) return;
    f.built = 1u;
    uint rank = get<UiNode>(e).paintRank;
    for (uint k = 0u; k < UiFieldMost; k++) {
        let slot = spawn;
        add child slot to e;
        add UiNode(box: uiCentred(float2(40.0, UiControlHeight)), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: rank + 1u,
            flags: k < f.count ? UiFlagTakesInput : UiFlagTakesInput | UiFlagHidden) to slot;
        add UiContainer(flags: UiIsContainer | UiHorizontal, main: UiAlignCenter, cross: UiAlignCenter, columns: 0u,
            padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to slot;
        add UiFlex(natural: float2(0.0, 0.0), minSize: float2(0.0, 0.0), maxSize: float2(0.0, 0.0), grow: 1.0, flags: 0u) to slot;
        add UiFill(colour: uiColour(UiThemeInset), radius: UiControlRadius, border: uiColour(UiThemeEdgeSubtle), borderWidth: 1.0) to slot;
        add UiTakesInput to slot;
        add UiFieldSlot(slot: k) to slot;
        add DrawOrder(f.order) to slot;
        let words = spawn;
        add child words to slot;
        add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 0u, flags: 0u) to words;
        add TextLine(count: 0u, size: UiEmLabel, colour: uiColour(UiThemeText)) to words;
        add UiFieldWords(slot: k) to words;
        add DrawOrder(f.order + 1u) to words;
    }
}

// A press on a slot starts a scrub; while it is held, the pointer's moves across scrub its number.
system ui2d_field_scrub
    after ui2d_press, input_ingest
    each entity s (in UiFieldSlot fs) with UiPressed
{
    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u) || !has<KeyBits>(input - 1u)) return;
    Pointer p = get<Pointer>(input - 1u);
    KeyBits k = get<KeyBits>(input - 1u);
    Entity field = parentOf(s);
    if (!has<UiNumberField>(field)) return;
    UiNumberField* f = at<UiNumberField>(field);
    if (f->held != fs.slot + 1u) { f->held = fs.slot + 1u; f->moved = 0u; f->carry = 0.0; return; }
    if (p.moved.x == 0.0 || f->typing != 0u) return;
    float scale = keyHeld(k, KeyLeftShift) || keyHeld(k, KeyRightShift) ? 0.1 : keyHeld(k, KeyLeftCtrl) || keyHeld(k, KeyRightCtrl) ? 10.0 : 1.0;
    // Bigger numbers move faster: a pixel moves `step` up to 10, a hundredth of the number past that.
    f->carry = f->carry + p.moved.x * f->step * scale * max(1.0, abs(fieldOf(f->value, fs.slot)) * 0.1);
    if (f->moved == 0u && abs(f->carry) < 3.0 * f->step * scale) return;
    f->moved = 1u;
    float was = fieldOf(f->value, fs.slot);
    float now = fieldKeep(was + f->carry, f->scalar);
    if (now == was) return;
    f->carry = f->carry - (now - was);
    if (f->scalar == UiFieldFloat) f->carry = 0.0;
    f->value = fieldWith(f->value, fs.slot, now);
    f->quiet = 0u;
    emit UiFieldChanged(field: field, value: f->value, done: 0u);
}

// A press let go: a scrub ends (said done); a click without a scrub types into the slot.
system ui2d_field_clicked
    after ui2d_field_scrub
    each event c of UiClicked
{
    if (!has<UiFieldSlot>(c.entity) || (c.buttons & 1u) == 0u) return;
    Entity field = parentOf(c.entity);
    if (!has<UiNumberField>(field)) return;
    UiNumberField* f = at<UiNumberField>(field);
    uint slot = get<UiFieldSlot>(c.entity).slot;
    f->held = 0u;
    if (f->moved != 0u) { f->moved = 0u; emit UiFieldChanged(field: field, value: f->value, done: 1u); return; }
    f->typing = slot + 1u;
    uiFieldSt[0] = 1u;
    uiFieldSt[1] = 1u;
}

// Every frame: the time since the user changed each field; a scrub let go off its slot ends as one let go on it.
system ui2d_field_tick
    after ui2d_field_clicked, input_ingest
    each entity e (inout UiNumberField f)
{
    f.quiet = min(f.quiet + 1u, 100000u);
    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u)) return;
    Pointer p = get<Pointer>(input - 1u);
    if (f.held != 0u && p.held == 0u && p.released != 0u) {
        if (f.moved != 0u) emit UiFieldChanged(field: e, value: f.value, done: 1u);
        f.held = 0u;
        f.moved = 0u;
    }
}

// Each slot's words: its number, or what is typed into it with a caret; each slot shown or hidden by the field's count,
// lit while hovered or typed into. The typing's keys are heard here, by the slot typed into.
public system ui2d_field_words
    after ui2d_field_tick, ui2d_theme_take
    each entity w (in UiFieldWords fw, inout TextLine t, inout UiNode n)
{
    Entity slot = parentOf(w);
    Entity field = parentOf(slot);
    if (!has<UiNumberField>(field)) return;
    UiNumberField* f = at<UiNumberField>(field);
    UiNode* sn = at<UiNode>(slot);
    // A slot shows while the field does (a field hidden hides its slots and their words) and its count reaches it.
    bool shows = fw.slot < f->count && (get<UiNode>(field).flags & UiFlagHidden) == 0u;
    sn->flags = shows ? sn->flags & ~UiFlagHidden : sn->flags | UiFlagHidden;
    n.flags = shows ? n.flags & ~UiFlagHidden : n.flags | UiFlagHidden;
    bool typing = f->typing == fw.slot + 1u;
    UiFill* fill = at<UiFill>(slot);
    fill->colour = uiColour(has<UiHovered>(slot) || has<UiPressed>(slot) ? UiThemeHover : UiThemeInset);
    fill->border = uiColour(typing ? UiThemeAccent : UiThemeEdgeSubtle);
    t.size = UiEmLabel;
    t.colour = uiColour(typing ? UiThemeTextBright : UiThemeText);
    if (!typing) {
        textClear(t);
        if (shows) fieldWrite(t, fieldOf(f->value, fw.slot), f->scalar);
        n.box = uiTextBox(t);
        return;
    }
    uint input = input_ingest.state[0];
    if (input == 0u || !has<KeyBits>(input - 1u) || !has<Pointer>(input - 1u)) return;
    KeyBits k = get<KeyBits>(input - 1u);
    Pointer p = get<Pointer>(input - 1u);
    bool whole = uiFieldSt[1] != 0u;
    // The typing starts with the number, chosen whole, and the caret.
    if (whole && (t.count == 0u || fieldAt(t, t.count - 1u) != 95u)) { textClear(t); fieldWrite(t, fieldOf(f->value, fw.slot), f->scalar); textPut(t, 95u); }
    bool drop = keyPressed(k, KeyEscape) || (p.pressed != 0u && !has<UiHovered>(slot));
    bool keep = keyPressed(k, KeyReturn) || keyPressed(k, KeyPadEnter) || keyPressed(k, KeyTab);
    if (drop || keep) {
        float v = fieldParse(t);
        if (keep && v == v) {
            f->value = fieldWith(f->value, fw.slot, fieldKeep(v, f->scalar));
            f->quiet = 0u;
            emit UiFieldChanged(field: field, value: f->value, done: 1u);
        }
        bool next = keep && keyPressed(k, KeyTab) && fw.slot + 1u < f->count;
        f->typing = next ? fw.slot + 2u : 0u;
        uiFieldSt[0] = next ? 1u : 0u;
        uiFieldSt[1] = 1u;
        textClear(t);
        fieldWrite(t, fieldOf(f->value, fw.slot), f->scalar);
        n.box = uiTextBox(t);
        return;
    }
    // A key typed: the first replaces a number chosen whole; Backspace takes the last character off.
    uint typed = 0u;
    for (uint code = Key1; code <= 55u && typed == 0u; code++) if (keyPressed(k, code)) typed = fieldChar(code);
    bool back = keyPressed(k, KeyBackspace);
    if (typed != 0u || back) {
        uint chars[32];
        uint m = 0u;
        if (!whole) for (uint i = 0u; i + 1u < t.count && m < 30u; i++) chars[m++] = fieldAt(t, i);
        if (back && m > 0u) m--;
        if (typed != 0u && m < 30u) chars[m++] = typed;
        textClear(t);
        for (uint i = 0u; i < m; i++) textPut(t, chars[i]);
        textPut(t, 95u);
        uiFieldSt[1] = 0u;
    }
    n.box = uiTextBox(t);
}
