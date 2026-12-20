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

void EditFocusedField(ui.Focus focus, ui.PointerState pointer, ui.PopupState popups, Pointer p, Keys keys, FieldState s)
{
    s.edited = ENTITY_NONE;
    s.done = 0;
    Entity e = has<FieldSettings>(focus.widget) ? focus.widget : ENTITY_NONE;
    bool hasFocus = e.id != ENTITY_NONE.id, gotFocus = hasFocus && e.id != s.field.id;
    if (e.id != s.field.id) {
        if (s.changed != 0 && has<FieldSettings>(s.field)) reportEdit(s, s.field, 1);
        s.field = e;
        s.changed = 0;
        s.offset = 0;
        s.clicks = 0;
        setTyping(hasFocus);
    }
    uint command = s.command;
    s.command = NoCommand;
    if (!hasFocus) return;
    bool hasKeys = ui.focusHasKeys(focus, popups);
    Keys k = {};
    if (hasKeys) k = keys;

    text.Text t = get<text.Text>(e);
    ui.Box b = get<ui.Box>(e);
    if (gotFocus) {
        s.original = t;
        s.anchor = 0;
        s.caret = t.count;
        s.caretTime = time;
    }
    s.caret = min(s.caret, t.count);
    s.anchor = min(s.anchor, t.count);
    uint oldCaret = s.caret;

    bool shift = keyHeld(k, KeyLeftShift) || keyHeld(k, KeyRightShift), ctrl = keyHeld(k, KeyLeftCtrl) || keyHeld(k, KeyRightCtrl);
    if ((p.held & 1) != 0 && pointer.active.id == e.id) selectByPointer(s, e, p, t, p.position.x - b.rect.x - b.padding + s.offset, shift);

    bool edited = false;
    uint caret = s.caret;
    if (keyTyped(k, KeyLeft)) caret = ctrl ? wordStart(t, caret) : s.caret != s.anchor && !shift ? min(s.caret, s.anchor) : max(caret, 1) - 1;
    if (keyTyped(k, KeyRight)) caret = ctrl ? wordEnd(t, caret) : s.caret != s.anchor && !shift ? max(s.caret, s.anchor) : min(caret + 1, t.count);
    if (keyPressed(k, KeyHome) || keyPressed(k, KeyUp)) caret = 0;
    if (keyPressed(k, KeyEnd) || keyPressed(k, KeyDown)) caret = t.count;
    if (anyCaretKey(k)) {
        s.caret = caret;
        if (!shift) s.anchor = caret;
    }
    if (ctrl && keyPressed(k, KeyA) || command == SelectAllCommand) { s.anchor = 0; s.caret = t.count; }
    bool cut = ctrl && keyPressed(k, KeyX) || command == CutCommand;
    if ((cut || ctrl && keyPressed(k, KeyC) || command == CopyCommand) && s.caret != s.anchor) {
        uint first = min(s.caret, s.anchor), last = max(s.caret, s.anchor);
        for (uint i = first; i < last; i++) copyChar(i - first, text.textGetChar(t, i));
        copyChars(last - first);
        if (cut) edited = removeSelection(s, t);
    }
    if (ctrl && keyPressed(k, KeyV) || command == PasteCommand) requestPaste();
    bool back = keyTyped(k, KeyBackspace);
    if (back || keyTyped(k, KeyDelete)) {
        if (s.caret == s.anchor) s.anchor = back ? (ctrl ? wordStart(t, s.caret) : max(s.caret, 1) - 1) : ctrl ? wordEnd(t, s.caret) : min(s.caret + 1, t.count);
        if (removeSelection(s, t)) edited = true;
    }
    FieldSettings settings = get<FieldSettings>(e);
    for (uint i = 0; hasKeys && i < typedText.count; i++) {
        uint point = typedText[i];
        if (point < 32 || point == 127 || settings.characters == NumberCharacters && !isNumberCharacter(point)) continue;
        if (removeSelection(s, t)) edited = true;
        if (t.count >= min(settings.maxLength, text.MaxTextChars)) break;
        text.textInsertChar(t, s.caret++, point);
        s.anchor = s.caret;
        edited = true;
    }

    bool enter = keyPressed(k, KeyReturn) || keyPressed(k, KeyPadEnter), escape = keyPressed(k, KeyEscape);
    if (escape) {
        edited = s.changed != 0 || edited;
        for (uint i = 0; i < 4; i++) t.chars[i] = s.original.chars[i];
        t.count = s.original.count;
    }
    text.layoutText(t);
    *at<text.Text>(e) = t;
    if (edited || enter) reportEdit(s, e, enter || escape ? 1 : 0);
    s.changed = enter || escape ? 0 : s.changed != 0 || edited ? 1 : 0;
    if (enter) s.original = t;
    if (escape) { ui.clearFocus(focus); return; }

    if (edited || s.caret != oldCaret) s.caretTime = time;
    float room = b.rect.z - 2 * b.padding, x = text.textGapAt(at<text.Text>(e), s.caret);
    s.offset = round(clamp(clamp(s.offset, x + CaretWidth - room, x), 0, max(t.width + CaretWidth - room, 0)));
}

const float CaretWidth = 2;

void reportEdit(inout FieldState s, Entity field, uint done)
{
    s.edited = field;
    s.done = done;
    cmd.Emit(Edited(field, done));
}

/// Places the caret at `x`, in pixels from the text's left, and selects from where the press started.
void selectByPointer(inout FieldState s, Entity e, Pointer p, text.Text t, float x, bool shift)
{
    uint gap = text.textGapNear(at<text.Text>(e), x);
    if ((p.pressed & 1) != 0) {
        s.clicks = time - s.clickTime < DoubleClickTime && all(abs(p.position - s.clickPosition) < 4) ? s.clicks + 1 : 1;
        s.clickTime = time;
        s.clickPosition = p.position;
        s.caretTime = time;
        s.caret = gap;
        if (!shift) s.anchor = gap;
        if (s.clicks == 2) { s.anchor = wordStart(t, min(gap + 1, t.count)); s.caret = wordEnd(t, s.anchor); }
        if (s.clicks >= 3) { s.anchor = 0; s.caret = t.count; }
    } else if (s.clicks == 1) s.caret = gap;
}

bool anyCaretKey(Keys k)
{
    return keyTyped(k, KeyLeft) || keyTyped(k, KeyRight) || keyPressed(k, KeyHome) || keyPressed(k, KeyEnd) || keyPressed(k, KeyUp) || keyPressed(k, KeyDown);
}

/// Removes the selected characters. Returns whether there were any.
bool removeSelection(inout FieldState s, inout text.Text t)
{
    uint first = min(s.caret, s.anchor), count = max(s.caret, s.anchor) - first;
    s.caret = first;
    s.anchor = first;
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
colour TextFieldLook(Entity e, in ui.Box b, in ui.Style style, in text.Text t, TextField, FieldState s, Theme theme, Pixel px)
{
    bool hasFocus = s.field.id == e.id;
    float2 size = b.rect.zw, pixel = 0.5 * size + px.local;
    float edge = ui.boxCoverage(px.local, size, style.cornerRadius), inside = ui.boxCoverage(px.local, size - 2, style.cornerRadius - 1);
    float4 c = lerp(theme.colours[hasFocus ? ThemeAccent : ThemeEdge], float4(b.background), inside);
    float offset = hasFocus ? s.offset : 0, x = pixel.x - b.padding + offset;
    bool inText = pixel.x >= b.padding - 1 && pixel.x < size.x - b.padding + 1;
    if (!inText) return float4(c.rgb, c.a * edge);
    if (hasFocus && abs(px.local.y) < 0.5 * text.textHeight(t.size)) {
        text.Text* line = at<text.Text>(e);
        float caret = round(text.textGapAt(line, s.caret)) - 1;
        if (s.caret != s.anchor) {
            float from = text.textGapAt(line, min(s.caret, s.anchor)), to = text.textGapAt(line, max(s.caret, s.anchor));
            if (x >= from && x < to) c = theme.colours[ThemeSelected];
        }
        if (x >= caret && x < caret + CaretWidth && frac((time - s.caretTime) / (2 * BlinkTime)) < 0.5) c = theme.colours[ThemeTextBright];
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
