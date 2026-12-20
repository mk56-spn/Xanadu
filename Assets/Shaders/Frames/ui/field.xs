module ui.field;
using engine.input;
using engine.text as text;
using engine.typing;
using ui.ui2d as ui;
using ui.theme;

// One-line text fields. The field's text is its Text component, 64 characters at most.
//
//     prefab NameField : fields.TextField { }
//     void Frame() { ui.HandleInput(); fields.HandleInput(); HandleEdits(); ui.Layout(); }
//     void HandleEdits(NameField, fields.Edited[] edits, in text.Text t) { … }
//
// Keys: arrows, Home and End, with Shift to select and Ctrl to move by word; Backspace and Delete, with Ctrl to delete a
// word; Ctrl+A, C, X and V. Escape restores the text from before the edit. A double click selects a word, a triple click all.

/// `maxLength` is the number of characters the field accepts. `characters` is AnyCharacters or NumberCharacters.
public component FieldSettings { uint maxLength = 64; uint characters; }
public const uint AnyCharacters = 0, NumberCharacters = 1;

public prefab TextField : ui.Widget {
    FieldSettings; ui.Control; ui.Focusable; ui.HandlesKeys; ui.ClipText; ui.CustomDraw;
    ui.Box(float2(160, 26), 8); ui.Style(ThemeInset, ThemeText, 4);
}

/// Text that is visible while the field is empty. Make it the field's child.
public prefab Placeholder : ui.Label { ui.CustomDraw; ui.ClipText; ui.Style(ThemeNone, ThemeTextMuted, 0); }

/// The user changed a field's text. `done` is 0 while the user is typing. It is 1 when Enter is pressed, changed or not, and
/// when the focus leaves the field after a change.
public event Edited { Entity field; uint done; }

/// The field being edited. `edited` and `done` have the same information as this frame's last Edited event, for systems that
/// run once.
public singleton FieldState {
    Entity edited;
    uint done;
    Entity field;       // the field that has the focus
    uint caret;         // the gap between characters where typed text goes
    uint anchor;        // the other end of the selection; equal to `caret` if nothing is selected
    float offset;       // how far the text is scrolled to the left, in pixels
    float caretTime;    // when the caret last moved; it blinks from then
    float clickTime;
    float2 clickPosition;
    uint clicks;        // clicks in a row: 2 selects a word, 3 everything
    uint changed;       // 1 if the text differs from `original`
    text.Text original;
    uint command;       // set it to one of the commands below before HandleInput, for the field that has the focus
}
public const uint NoCommand = 0, CutCommand = 1, CopyCommand = 2, PasteCommand = 3, SelectAllCommand = 4;

/// Updates the focused field from the keyboard and the pointer. Call it after ui.HandleInput.
public void HandleInput() { EditFocusedField(); }

/// Seconds between the clicks of a double click, and between the caret's blinks.
const float DoubleClickTime = 0.35, BlinkTime = 0.5;

void EditFocusedField()
{
    FieldState.edited = ENTITY_NONE;
    FieldState.done = 0;
    Entity e = has<FieldSettings>(ui.Focus.widget) ? ui.Focus.widget : ENTITY_NONE;
    bool hasFocus = e.id != ENTITY_NONE.id, gotFocus = hasFocus && e.id != FieldState.field.id;
    if (e.id != FieldState.field.id) {
        if (FieldState.changed != 0 && has<FieldSettings>(FieldState.field)) reportEdit(FieldState.field, 1);
        FieldState.field = e;
        FieldState.changed = 0;
        FieldState.offset = 0;
        FieldState.clicks = 0;
        setTyping(hasFocus);
    }
    uint command = FieldState.command;
    FieldState.command = NoCommand;
    if (!hasFocus) return;
    bool hasKeys = ui.focusHasKeys();

    text.Text t = get<text.Text>(e);
    ui.Box b = get<ui.Box>(e);
    if (gotFocus) {
        FieldState.original = t;
        FieldState.anchor = 0;
        FieldState.caret = t.count;
        FieldState.caretTime = time;
    }
    FieldState.caret = min(FieldState.caret, t.count);
    FieldState.anchor = min(FieldState.anchor, t.count);
    uint oldCaret = FieldState.caret;

    bool shift = hasKeys && (keyHeld(KeyLeftShift) || keyHeld(KeyRightShift)), ctrl = hasKeys && (keyHeld(KeyLeftCtrl) || keyHeld(KeyRightCtrl));
    bool left = hasKeys && keyTyped(KeyLeft), right = hasKeys && keyTyped(KeyRight);
    bool home = hasKeys && (keyPressed(KeyHome) || keyPressed(KeyUp)), end = hasKeys && (keyPressed(KeyEnd) || keyPressed(KeyDown));
    bool backspace = hasKeys && keyTyped(KeyBackspace), del = hasKeys && keyTyped(KeyDelete);
    bool enter = hasKeys && (keyPressed(KeyReturn) || keyPressed(KeyPadEnter)), escape = hasKeys && keyPressed(KeyEscape);
    if ((Pointer.held & 1) != 0 && ui.PointerState.active.id == e.id) selectByPointer(e, t, Pointer.position.x - b.rect.x - b.padding + FieldState.offset, shift);

    bool edited = false;
    uint caret = FieldState.caret;
    if (left) caret = ctrl ? wordStart(t, caret) : FieldState.caret != FieldState.anchor && !shift ? min(FieldState.caret, FieldState.anchor) : max(caret, 1) - 1;
    if (right) caret = ctrl ? wordEnd(t, caret) : FieldState.caret != FieldState.anchor && !shift ? max(FieldState.caret, FieldState.anchor) : min(caret + 1, t.count);
    if (home) caret = 0;
    if (end) caret = t.count;
    if (left || right || home || end) {
        FieldState.caret = caret;
        if (!shift) FieldState.anchor = caret;
    }
    if (ctrl && keyPressed(KeyA) || command == SelectAllCommand) { FieldState.anchor = 0; FieldState.caret = t.count; }
    bool cut = ctrl && keyPressed(KeyX) || command == CutCommand;
    if ((cut || ctrl && keyPressed(KeyC) || command == CopyCommand) && FieldState.caret != FieldState.anchor) {
        uint first = min(FieldState.caret, FieldState.anchor), last = max(FieldState.caret, FieldState.anchor);
        for (uint i = first; i < last; i++) copyChar(i - first, text.textGetChar(t, i));
        copyChars(last - first);
        if (cut) edited = removeSelection(t);
    }
    if (ctrl && keyPressed(KeyV) || command == PasteCommand) requestPaste();
    if (backspace || del) {
        if (FieldState.caret == FieldState.anchor) FieldState.anchor = backspace ? (ctrl ? wordStart(t, FieldState.caret) : max(FieldState.caret, 1) - 1) : ctrl ? wordEnd(t, FieldState.caret) : min(FieldState.caret + 1, t.count);
        if (removeSelection(t)) edited = true;
    }
    FieldSettings settings = get<FieldSettings>(e);
    for (uint i = 0; hasKeys && i < typedText.count; i++) {
        uint point = typedText[i];
        if (point < 32 || point == 127 || settings.characters == NumberCharacters && !isNumberCharacter(point)) continue;
        if (removeSelection(t)) edited = true;
        if (t.count >= min(settings.maxLength, text.MaxTextChars)) break;
        text.textInsertChar(t, FieldState.caret++, point);
        FieldState.anchor = FieldState.caret;
        edited = true;
    }

    if (escape) {
        edited = FieldState.changed != 0 || edited;
        for (uint i = 0; i < 4; i++) t.chars[i] = FieldState.original.chars[i];
        t.count = FieldState.original.count;
    }
    text.layoutText(t);
    *at<text.Text>(e) = t;
    if (edited || enter) reportEdit(e, enter || escape ? 1 : 0);
    FieldState.changed = enter || escape ? 0 : FieldState.changed != 0 || edited ? 1 : 0;
    if (enter) FieldState.original = t;
    if (escape) { ui.clearFocus(); return; }

    if (edited || FieldState.caret != oldCaret) FieldState.caretTime = time;
    float room = b.rect.z - 2 * b.padding, x = text.textGapAt(at<text.Text>(e), FieldState.caret);
    FieldState.offset = round(clamp(clamp(FieldState.offset, x + CaretWidth - room, x), 0, max(t.width + CaretWidth - room, 0)));
}

const float CaretWidth = 2;

void reportEdit(Entity field, uint done)
{
    FieldState.edited = field;
    FieldState.done = done;
    cmd.Emit(Edited(field, done));
}

/// Places the caret at `x`, in pixels from the text's left, and selects from where the press started.
void selectByPointer(Entity e, text.Text t, float x, bool shift)
{
    uint gap = text.textGapNear(at<text.Text>(e), x);
    if ((Pointer.pressed & 1) != 0) {
        FieldState.clicks = time - FieldState.clickTime < DoubleClickTime && all(abs(Pointer.position - FieldState.clickPosition) < 4) ? FieldState.clicks + 1 : 1;
        FieldState.clickTime = time;
        FieldState.clickPosition = Pointer.position;
        FieldState.caretTime = time;
        FieldState.caret = gap;
        if (!shift) FieldState.anchor = gap;
        if (FieldState.clicks == 2) { FieldState.anchor = wordStart(t, min(gap + 1, t.count)); FieldState.caret = wordEnd(t, FieldState.anchor); }
        if (FieldState.clicks >= 3) { FieldState.anchor = 0; FieldState.caret = t.count; }
    } else if (FieldState.clicks == 1) FieldState.caret = gap;
}

/// Removes the selected characters. Returns whether there were any.
bool removeSelection(inout text.Text t)
{
    uint first = min(FieldState.caret, FieldState.anchor), count = max(FieldState.caret, FieldState.anchor) - first;
    FieldState.caret = first;
    FieldState.anchor = first;
    if (count == 0) return false;
    text.textRemove(t, first, count);
    return true;
}

bool isSpace(text.Text t, uint i) { return text.textGetChar(t, i) == 32; }

/// The start of the word that ends at or contains the gap `i`.
uint wordStart(text.Text t, uint i)
{
    while (i > 0 && isSpace(t, i - 1)) i--;
    while (i > 0 && !isSpace(t, i - 1)) i--;
    return i;
}

/// The end of the word that starts at or contains the gap `i`.
uint wordEnd(text.Text t, uint i)
{
    while (i < t.count && isSpace(t, i)) i++;
    while (i < t.count && !isSpace(t, i)) i++;
    return i;
}

/// Digits, '.', '-' and '+'.
bool isNumberCharacter(uint point) { return point >= 48 && point <= 57 || point == 46 || point == 45 || point == 43; }

/// Draws the field: background, border, selection, text and caret.
colour TextFieldLook(Entity e, in ui.Box b, in ui.Style style, in text.Text t, TextField, Pixel px)
{
    bool hasFocus = FieldState.field.id == e.id;
    float2 size = b.rect.zw, pixel = 0.5 * size + px.local;
    float edge = ui.boxCoverage(px.local, size, style.cornerRadius), inside = ui.boxCoverage(px.local, size - 2, style.cornerRadius - 1);
    float4 c = lerp(Theme.colours[hasFocus ? ThemeAccent : ThemeEdge], float4(b.background), inside);
    float offset = hasFocus ? FieldState.offset : 0, x = pixel.x - b.padding + offset;
    bool inText = pixel.x >= b.padding - 1 && pixel.x < size.x - b.padding + 1;
    if (!inText) return float4(c.rgb, c.a * edge);
    if (hasFocus && abs(px.local.y) < 0.5 * text.textHeight(t.size)) {
        text.Text* line = at<text.Text>(e);
        float caret = round(text.textGapAt(line, FieldState.caret)) - 1;
        if (FieldState.caret != FieldState.anchor) {
            float from = text.textGapAt(line, min(FieldState.caret, FieldState.anchor)), to = text.textGapAt(line, max(FieldState.caret, FieldState.anchor));
            if (x >= from && x < to) c = Theme.colours[ThemeSelected];
        }
        if (x >= caret && x < caret + CaretWidth && frac((time - FieldState.caretTime) / (2 * BlinkTime)) < 0.5) c = Theme.colours[ThemeTextBright];
    }
    float4 textRect = float4(b.rect.x + b.padding - offset, b.rect.y, size.x, size.y);
    if (t.count != 0) c.rgb = lerp(c.rgb, t.colour.rgb, t.colour.a * text.textCoverage(at<text.Text>(e), textRect, b.rect.xy + pixel));
    return float4(c.rgb, c.a * edge);
}

colour PlaceholderLook(Entity e, in ui.Box b, in text.Text t, Placeholder, Pixel px)
{
    if (at<text.Text>(parentOf(e))->count != 0) return float4(0, 0, 0, 0);
    return float4(t.colour.rgb, t.colour.a * text.textCoverage(at<text.Text>(e), b.rect, b.rect.xy + 0.5 * b.rect.zw + px.local));
}
